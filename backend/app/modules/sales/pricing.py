"""销售定价与折扣引擎（对标 BC Table 7002 Sales Price / Table 7004 Line Discount / Customer Price & Disc Groups / Table 19 Invoice Discount）。"""

from __future__ import annotations

from datetime import date, datetime, timezone
from decimal import Decimal
from enum import StrEnum

from sqlalchemy import Date, DateTime, Integer, String, select
from sqlalchemy.orm import Mapped, Session, mapped_column

from app.core.primitives import ConflictError, ValidationError
from app.infra.db import Base, ExactDecimal
from app.modules.inventory import get_item_dto
from app.modules.receivables import get_customer_dto
from app.modules.sales.models import SalesDocStatus, SalesHeader
from app.modules.sales.posting.buffer import get_lcy_step, round_lcy


def _utcnow() -> datetime:
    return datetime.now(timezone.utc)


class SalesPriceType(StrEnum):
    CUSTOMER = "customer"
    PRICE_GROUP = "price_group"
    ALL = "all"


class SalesDiscType(StrEnum):
    CUSTOMER = "customer"
    DISC_GROUP = "disc_group"
    ALL = "all"


class CustomerPriceGroup(Base):
    __tablename__ = "sal_customer_price_group"

    code: Mapped[str] = mapped_column(String(30), primary_key=True)
    description: Mapped[str] = mapped_column(String(200), nullable=False, default="")


class CustomerDiscGroup(Base):
    __tablename__ = "sal_customer_disc_group"

    code: Mapped[str] = mapped_column(String(30), primary_key=True)
    description: Mapped[str] = mapped_column(String(200), nullable=False, default="")


class CustomerGroupAssignment(Base):
    __tablename__ = "sal_customer_group_assign"

    customer_code: Mapped[str] = mapped_column(String(40), primary_key=True)
    price_group_code: Mapped[str | None] = mapped_column(String(30), nullable=True)
    disc_group_code: Mapped[str | None] = mapped_column(String(30), nullable=True)


class SalesPrice(Base):
    __tablename__ = "sal_price_list"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    sales_type: Mapped[str] = mapped_column(String(20), nullable=False, default=SalesPriceType.ALL.value)
    sales_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    item_code: Mapped[str] = mapped_column(String(40), nullable=False)
    uom_code: Mapped[str | None] = mapped_column(String(20), nullable=True)
    min_quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    starting_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    ending_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    unit_price: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class SalesLineDiscount(Base):
    __tablename__ = "sal_line_discount"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    sales_type: Mapped[str] = mapped_column(String(20), nullable=False, default=SalesDiscType.ALL.value)
    sales_code: Mapped[str | None] = mapped_column(String(40), nullable=True)
    item_code: Mapped[str] = mapped_column(String(40), nullable=False)
    min_quantity: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    starting_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    ending_date: Mapped[date | None] = mapped_column(Date, nullable=True)
    discount_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


class SalesInvoiceDiscount(Base):
    __tablename__ = "sal_invoice_discount"

    id: Mapped[int] = mapped_column(Integer, primary_key=True, autoincrement=True)
    customer_code: Mapped[str] = mapped_column(String(40), nullable=False)
    min_amount_lcy: Mapped[Decimal] = mapped_column(ExactDecimal(18, 6), nullable=False, default=Decimal("0"))
    discount_pct: Mapped[Decimal] = mapped_column(ExactDecimal(9, 4), nullable=False)
    created_at: Mapped[datetime] = mapped_column(DateTime(timezone=True), nullable=False, default=_utcnow)


def upsert_customer_price_group(db: Session, *, code: str, description: str = "") -> CustomerPriceGroup:
    c = code.strip().upper()
    row = db.get(CustomerPriceGroup, c)
    if row is None:
        row = CustomerPriceGroup(code=c, description=description)
        db.add(row)
    else:
        row.description = description
    db.flush()
    return row


def upsert_customer_disc_group(db: Session, *, code: str, description: str = "") -> CustomerDiscGroup:
    c = code.strip().upper()
    row = db.get(CustomerDiscGroup, c)
    if row is None:
        row = CustomerDiscGroup(code=c, description=description)
        db.add(row)
    else:
        row.description = description
    db.flush()
    return row


def assign_customer_groups(
    db: Session,
    *,
    customer_code: str,
    price_group_code: str | None,
    disc_group_code: str | None,
) -> CustomerGroupAssignment:
    ccode = get_customer_dto(db, customer_code).code
    pg = price_group_code.strip().upper() if price_group_code else None
    dg = disc_group_code.strip().upper() if disc_group_code else None
    if pg and db.get(CustomerPriceGroup, pg) is None:
        raise ValidationError(f"客户价格组不存在: {pg}")
    if dg and db.get(CustomerDiscGroup, dg) is None:
        raise ValidationError(f"客户折扣组不存在: {dg}")
    row = db.get(CustomerGroupAssignment, ccode)
    if row is None:
        row = CustomerGroupAssignment(customer_code=ccode, price_group_code=pg, disc_group_code=dg)
        db.add(row)
    else:
        row.price_group_code = pg
        row.disc_group_code = dg
    db.flush()
    return row


def create_sales_price(
    db: Session,
    *,
    sales_type: SalesPriceType,
    sales_code: str | None,
    item_code: str,
    uom_code: str | None,
    min_quantity: Decimal,
    starting_date: date | None,
    ending_date: date | None,
    unit_price: Decimal,
) -> SalesPrice:
    icode = get_item_dto(db, item_code).code
    scode = sales_code.strip().upper() if sales_code else None
    if sales_type == SalesPriceType.CUSTOMER:
        if not scode:
            raise ValidationError("sales_type=customer 时必须指定 sales_code")
        scode = get_customer_dto(db, scode).code
    elif sales_type == SalesPriceType.PRICE_GROUP:
        if not scode or db.get(CustomerPriceGroup, scode) is None:
            raise ValidationError(f"客户价格组不存在: {scode}")
    else:
        scode = None

    if starting_date and ending_date and ending_date < starting_date:
        raise ValidationError("结束日期不能早于起始日期")

    row = SalesPrice(
        sales_type=sales_type.value,
        sales_code=scode,
        item_code=icode,
        uom_code=uom_code.strip().upper() if uom_code else None,
        min_quantity=min_quantity,
        starting_date=starting_date,
        ending_date=ending_date,
        unit_price=unit_price,
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def list_sales_prices(db: Session, *, item_code: str | None = None) -> list[SalesPrice]:
    stmt = select(SalesPrice).order_by(SalesPrice.item_code, SalesPrice.min_quantity)
    if item_code:
        stmt = stmt.where(SalesPrice.item_code == item_code.strip().upper())
    return list(db.execute(stmt).scalars().all())


def create_sales_line_discount(
    db: Session,
    *,
    sales_type: SalesDiscType,
    sales_code: str | None,
    item_code: str,
    min_quantity: Decimal,
    starting_date: date | None,
    ending_date: date | None,
    discount_pct: Decimal,
) -> SalesLineDiscount:
    icode = get_item_dto(db, item_code).code
    scode = sales_code.strip().upper() if sales_code else None
    if sales_type == SalesDiscType.CUSTOMER:
        if not scode:
            raise ValidationError("sales_type=customer 时必须指定 sales_code")
        scode = get_customer_dto(db, scode).code
    elif sales_type == SalesDiscType.DISC_GROUP:
        if not scode or db.get(CustomerDiscGroup, scode) is None:
            raise ValidationError(f"客户折扣组不存在: {scode}")
    else:
        scode = None

    row = SalesLineDiscount(
        sales_type=sales_type.value,
        sales_code=scode,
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


def create_sales_invoice_discount(
    db: Session,
    *,
    customer_code: str,
    min_amount_lcy: Decimal,
    discount_pct: Decimal,
) -> SalesInvoiceDiscount:
    ccode = get_customer_dto(db, customer_code).code
    row = SalesInvoiceDiscount(
        customer_code=ccode,
        min_amount_lcy=min_amount_lcy,
        discount_pct=discount_pct,
    )
    db.add(row)
    db.flush()
    db.refresh(row)
    return row


def resolve_best_sales_price(
    db: Session,
    *,
    customer_code: str,
    item_code: str,
    quantity: Decimal,
    as_of_date: date,
    uom_code: str | None = None,
) -> tuple[Decimal | None, Decimal]:
    """
    BC 最优销售价解析：
    综合匹配「指定客户 / 所属客户价格组 / 全体客户」，在有效期与最小起订量满足的记录中取最低价与最高行折扣。
    """
    ccode = customer_code.strip().upper()
    icode = item_code.strip().upper()
    abs_qty = abs(quantity)
    uom = uom_code.strip().upper() if uom_code else None

    assign = db.get(CustomerGroupAssignment, ccode)
    pg_code = assign.price_group_code if assign else None
    dg_code = assign.disc_group_code if assign else None

    prices = db.execute(select(SalesPrice).where(SalesPrice.item_code == icode)).scalars().all()
    best_price: Decimal | None = None
    for p in prices:
        if p.sales_type == SalesPriceType.CUSTOMER.value and p.sales_code != ccode:
            continue
        if p.sales_type == SalesPriceType.PRICE_GROUP.value and (not pg_code or p.sales_code != pg_code):
            continue
        if uom and p.uom_code and p.uom_code != uom:
            continue
        if Decimal(p.min_quantity) > abs_qty:
            continue
        if p.starting_date and as_of_date < p.starting_date:
            continue
        if p.ending_date and as_of_date > p.ending_date:
            continue
        up = Decimal(p.unit_price)
        if best_price is None or up < best_price:
            best_price = up

    discs = db.execute(select(SalesLineDiscount).where(SalesLineDiscount.item_code == icode)).scalars().all()
    best_disc = Decimal("0")
    for d in discs:
        if d.sales_type == SalesDiscType.CUSTOMER.value and d.sales_code != ccode:
            continue
        if d.sales_type == SalesDiscType.DISC_GROUP.value and (not dg_code or d.sales_code != dg_code):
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

    return best_price, best_disc


def calculate_sales_invoice_discount(db: Session, hdr: SalesHeader) -> tuple[Decimal, Decimal]:
    if hdr.status not in (SalesDocStatus.DRAFT.value, SalesDocStatus.RELEASED.value):
        raise ConflictError(f"销售单 {hdr.document_no} 状态为 {hdr.status}，无法重新计算发票折扣")

    step = get_lcy_step(db)
    base_amt = sum((Decimal(ln.line_amount) for ln in hdr.lines if Decimal(ln.line_amount) > 0), Decimal("0"))
    tiers = (
        db.execute(
            select(SalesInvoiceDiscount)
            .where(SalesInvoiceDiscount.customer_code == hdr.customer_code)
            .order_by(SalesInvoiceDiscount.min_amount_lcy.desc())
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
