"""Stage 0/5 基础设施：总账过账缓冲器（对标 BC Table 49 Invoice Posting Buffer）与上下文容器。"""

from __future__ import annotations

from dataclasses import dataclass, field
from datetime import date
from decimal import Decimal, ROUND_HALF_UP
from typing import Any

from sqlalchemy.orm import Session

from app.core.primitives import ValidationError
from app.modules.gl import PostingLineInput, get_currency_rounding_precision, get_gl_setup, post_entries
from app.modules.payables import VendorOut
from app.modules.purchases.models import PurchaseHeader, PurchaseLine


def round_lcy(value: Decimal, step: Decimal) -> Decimal:
    sign = Decimal("-1") if value < 0 else Decimal("1")
    units = (abs(value) / step).quantize(Decimal("1"), rounding=ROUND_HALF_UP)
    res = (units * step) * sign
    return Decimal("0") if res == 0 else res


def get_lcy_step(db: Session) -> Decimal:
    setup = get_gl_setup(db)
    return get_currency_rounding_precision(db, setup.lcy_code)


class GlPostingBuffer:
    """
    BC Table 49 风格总账过账缓冲器：
    - 收集来自存货、固定资产、费用、增值税、预提税、应付往来的所有总账借贷行；
    - 剔除 0 金额行，重新编号 `line_no`；
    - 在一次原子调用 `gl.post_entries()` 中生成唯一 `gl_transaction_no`，确保整张单据只有一张总账凭证。
    """

    def __init__(self) -> None:
        self.lines: list[PostingLineInput] = []

    def add(self, line: PostingLineInput) -> None:
        if Decimal(line.amount) == 0:
            return
        self.lines.append(line)

    def extend(self, lines: list[PostingLineInput]) -> None:
        for ln in lines:
            self.add(ln)

    @property
    def total_debit(self) -> Decimal:
        return sum((Decimal(ln.amount) for ln in self.lines if Decimal(ln.amount) > 0), Decimal("0"))

    @property
    def total_credit(self) -> Decimal:
        return sum((abs(Decimal(ln.amount)) for ln in self.lines if Decimal(ln.amount) < 0), Decimal("0"))

    @property
    def net_balance(self) -> Decimal:
        return sum((Decimal(ln.amount) for ln in self.lines), Decimal("0"))

    def flush_to_gl(self, db: Session, *, user_id: str) -> int | None:
        if not self.lines:
            return None
        if self.net_balance != 0:
            raise ValidationError(
                f"总账缓冲器借贷不平：借方 {self.total_debit} != 贷方 {self.total_credit}（差额 {self.net_balance}）"
            )
        numbered: list[PostingLineInput] = []
        for idx, ln in enumerate(self.lines, start=1):
            numbered.append(
                PostingLineInput(
                    line_no=idx,
                    account_id=ln.account_id,
                    posting_date=ln.posting_date,
                    document_date=ln.document_date,
                    document_no=ln.document_no,
                    amount=ln.amount,
                    description=ln.description,
                    document_type=ln.document_type,
                    source_currency_code=ln.source_currency_code,
                    source_amount=ln.source_amount,
                    acy_amount=ln.acy_amount,
                    dimension_set_id=ln.dimension_set_id,
                    source_code=ln.source_code,
                    reason_code=ln.reason_code,
                    system_created=ln.system_created,
                )
            )
        tx_no, _reg, _entries = post_entries(db, numbered, user_id=user_id)
        return int(tx_no)


@dataclass
class ComputedPurchaseLine:
    """Stage 2 计算后的单行明细快照。"""

    line: PurchaseLine
    qty_to_receive: Decimal = Decimal("0")
    qty_to_invoice: Decimal = Decimal("0")
    effective_unit_cost: Decimal = Decimal("0")
    gross_before_discount_lcy: Decimal = Decimal("0")
    line_discount_lcy: Decimal = Decimal("0")
    invoice_discount_lcy: Decimal = Decimal("0")
    net_excl_vat_lcy: Decimal = Decimal("0")
    deductible_vat_lcy: Decimal = Decimal("0")
    non_deductible_vat_lcy: Decimal = Decimal("0")
    total_vat_lcy: Decimal = Decimal("0")
    capitalized_cost_lcy: Decimal = Decimal("0")
    tax_gl_lines: list[PostingLineInput] = field(default_factory=list)
    pending_vat_rows: list[dict[str, Any]] = field(default_factory=list)


@dataclass
class PurchasePostingContext:
    """贯穿 7 阶段采购过账管线的共享上下文。"""

    header: PurchaseHeader
    vendor: VendorOut
    posting_date: date
    lcy_step: Decimal
    ap_account_id: int
    dimension_set_id: int | None
    dimensions: dict[str, str] | None
    user_id: str
    receive: bool
    invoice: bool
    is_credit: bool
    auto_apply_credit: bool = False

    computed_lines: list[ComputedPurchaseLine] = field(default_factory=list)
    gl_buffer: GlPostingBuffer = field(default_factory=GlPostingBuffer)

    # 汇总金额（发票/贷项通知单）
    subtotal_lcy: Decimal = Decimal("0")
    invoice_discount_lcy: Decimal = Decimal("0")
    tax_amount_lcy: Decimal = Decimal("0")
    non_deductible_vat_lcy: Decimal = Decimal("0")
    wht_amount_lcy: Decimal = Decimal("0")
    prepayment_deducted_lcy: Decimal = Decimal("0")
    prepayment_deducted_vat_lcy: Decimal = Decimal("0")
    prepayment_deducted_gross_lcy: Decimal = Decimal("0")
    prepayment_account_id: int | None = None
    prepayment_tax_gl_lines: list[PostingLineInput] = field(default_factory=list)
    total_amount_lcy: Decimal = Decimal("0")
    net_payable_lcy: Decimal = Decimal("0")

    # 待落库的税账行与子账回写 ID
    pending_vat_rows: list[dict[str, Any]] = field(default_factory=list)
    pending_wht_row: dict[str, Any] | None = None
    wht_gl_line: PostingLineInput | None = None
    created_ile_nos: list[int] = field(default_factory=list)
    created_ve_nos: list[int] = field(default_factory=list)
    created_fa_entry_nos: list[int] = field(default_factory=list)
    received_item_entry_nos: list[int] = field(default_factory=list)
    inventory_actual_cost_touched: bool = False

    # 归档单号与最终结果
    posted_receipt_no: str | None = None
    posted_invoice_no: str | None = None
    posted_credit_memo_no: str | None = None
    gl_transaction_no: int | None = None
    vendor_ledger_entry_no: int | None = None
    vat_entry_nos: list[int] = field(default_factory=list)
    wht_entry_no: int | None = None
    applied_entry_no: int | None = None
    applied_amount_lcy: Decimal = Decimal("0")
