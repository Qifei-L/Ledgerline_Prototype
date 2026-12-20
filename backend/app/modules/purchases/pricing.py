"""采购定价与折扣引擎（对标 BC Table 7012 Purchase Price / Table 7014 Line Discount / Table 24 Vendor Invoice Discount）。"""

from __future__ import annotations

from datetime import date, datetime, timezone
from decimal import Decimal

from sqlalchemy import Date, DateTime, Integer, String, select
from sqlalchemy.orm import Mapped, Session, mapped_column

from app.core.primitives import ConflictError, ValidationError
from app.infra.db import Base, ExactDecimal
from app.modules.inventory import get_item_dto
from app.modules.payables import get_vendor_dto
from app.modules.purchases.models import PurchaseDocStatus, PurchaseHeader
from app.modules.purchases.posting.buffer import get_lcy_step, round_lcy


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


class PurchasePrice(Base):
    __tablename__ = "pur_price_list"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    vendor_code: Mapped[str | None] = mapped_column(String(40), nullable=True)  # None = 全部供应商通用价
    item_code: Mapped[str] = mapped_column(String(40), nullable=False)
    uom_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    min_quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    starting_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    ending_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    unit_cost: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class PurchaseLineDiscount(Base):
    __tablename__ = "pur_line_discount"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    vendor_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    item_code: Mapped[str] = mapped_column(String(40), nullable=False)
    min_quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    starting_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    ending_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    discount_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class PurchaseInvoiceDiscount(Base):
    __tablename__ = "pur_invoice_discount"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    vendor_code: Mapped[str] = mapped_column(String(40), nullable=False)
    min_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    discount_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


def create_purchase_price(
    db: Session,
    *,
    vendor_code: str | None,
    item_code: str,
    uom_code: str | None,
    min_quantity: Decimal,
    starting_date: date | None,
    ending_date: date | None,
    unit_cost: Decimal,
) -> PurchasePrice:
    vcode = get_vendor_dto(db, vendor_code).code if vendor_code else None
    icode = get_item_dto(db, item_code).code
    if starting_date and ending_date and ending_date < starting_date:
        raise ValidationError("结束日期不能早于起始日期")
    row = PurchasePrice(
        vendor_code=vcode,
        item_code=icode,
        uom_code=uom_code.strip().upper() if uom_code else None,
        min_quantity=min_quantity,
        starting_date=starting_date,
        ending_date=ending_date,
        unit_cost=unit_cost,
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def list_purchase_prices(
    db: Session,
    *,
    vendor_code: str | None = None,
    item_code: str | None = None,
) -> list[PurchasePrice]:
    stmt = select(PurchasePrice).order_by(PurchasePrice.item_code, PurchasePrice.min_quantity)
    if vendor_code:
        stmt = stmt.where(PurchasePrice.vendor_code == vendor_code.strip().upper())
    if item_code:
        stmt = stmt.where(PurchasePrice.item_code == item_code.strip().upper())
    return list(db.execute(stmt).scalars().all())


def create_purchase_line_discount(
    db: Session,
    *,
    vendor_code: str | None,
    item_code: str,
    min_quantity: Decimal,
    starting_date: date | None,
    ending_date: date | None,
    discount_pct: Decimal,
) -> PurchaseLineDiscount:
    vcode = get_vendor_dto(db, vendor_code).code if vendor_code else None
    icode = get_item_dto(db, item_code).code
    row = PurchaseLineDiscount(
        vendor_code=vcode,
        item_code=icode,
        min_quantity=min_quantity,
        starting_date=starting_date,
        ending_date=ending_date,
        discount_pct=discount_pct,
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def create_purchase_invoice_discount(
    db: Session,
    *,
    vendor_code: str,
    min_amount_lcy: Decimal,
    discount_pct: Decimal,
) -> PurchaseInvoiceDiscount:
    vcode = get_vendor_dto(db, vendor_code).code
    row = PurchaseInvoiceDiscount(
        vendor_code=vcode,
        min_amount_lcy=min_amount_lcy,
        discount_pct=discount_pct,
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def resolve_best_purchase_price(
    db: Session,
    *,
    vendor_code: str,
    item_code: str,
    quantity: Decimal,
    as_of_date: date,
    uom_code: str | None = None,
) -> tuple[Decimal | None, Decimal]:
    """
    BC 最优采购价解析：
    - 筛选匹配 vendor_code（或通用 None）、item_code、有效期、min_quantity <= abs(quantity) 的记录；
    - 取最低单价（Best Price）与最高行折扣（Best Line Discount）。
    """
    vcode = vendor_code.strip().upper()
    icode = item_code.strip().upper()
    abs_qty = abs(quantity)
    uom = uom_code.strip().upper() if uom_code else None

    prices = db.execute(select(PurchasePrice).where(PurchasePrice.item_code == icode)).scalars().all()
    best_cost: Decimal | None = None
    for p in prices:
        if p.vendor_code is not None and p.vendor_code != vcode:
            continue
        if uom and p.uom_code and p.uom_code != uom:
            continue
        if Decimal(p.min_quantity) > abs_qty:
            continue
        if p.starting_date and as_of_date < p.starting_date:
            continue
        if p.ending_date and as_of_date > p.ending_date:
            continue
        uc = Decimal(p.unit_cost)
        if best_cost is None or uc < best_cost:
            best_cost = uc

    discs = db.execute(select(PurchaseLineDiscount).where(PurchaseLineDiscount.item_code == icode)).scalars().all()
    best_disc = Decimal("0")
    for d in discs:
        if d.vendor_code is not None and d.vendor_code != vcode:
            continue
        if Decimal(d.min_quantity) > abs_qty:
            continue
        if d.starting_date and as_of_date < d.starting_date:
            continue
        if d.ending_date and as_of_date > d.ending_date:
            continue
        dp = Decimal(d.discount_pct)
        if dp > best_disc:
            best_disc = dp

    return best_cost, best_disc


def calculate_purchase_invoice_discount(db: Session, hdr: PurchaseHeader) -> tuple[Decimal, Decimal]:
    """根据供应商整单发票折扣阶梯表（PurchaseInvoiceDiscount），自动计算并写入草稿表头折扣。"""
    if hdr.status not in (PurchaseDocStatus.DRAFT.value, PurchaseDocStatus.RELEASED.value):
        raise ConflictError(f"采购单 {hdr.document_no} 状态为 {hdr.status}，无法重新计算发票折扣")

    step = get_lcy_step(db)
    base_amt = sum((Decimal(ln.line_amount) for ln in hdr.lines if Decimal(ln.line_amount) > 0), Decimal("0"))
    tiers = (
        db.execute(
            select(PurchaseInvoiceDiscount)
            .where(PurchaseInvoiceDiscount.vendor_code == hdr.vendor_code)
            .order_by(PurchaseInvoiceDiscount.min_amount_lcy.desc())
        )
        .scalars()
        .all()
    )
    matched_pct = Decimal("0")
    for t in tiers:
        if base_amt >= Decimal(t.min_amount_lcy):
            matched_pct = Decimal(t.discount_pct)
            break

    disc_amt = round_lcy(base_amt * matched_pct / Decimal("100"), step) if matched_pct > 0 else Decimal("0")
    hdr.invoice_discount_pct = matched_pct
    hdr.invoice_discount_amount_lcy = disc_amt
    db.flush()
    return matched_pct, disc_amt
