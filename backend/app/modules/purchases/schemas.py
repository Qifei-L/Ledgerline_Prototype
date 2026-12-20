"""采购模块 Pydantic v2 DTO（含分批收货/开票、Get Receipt Lines、Undo Receipt、Preview Posting）。"""

from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal

from typing import Literal

from pydantic import BaseModel, ConfigDict, Field, field_validator

from app.modules.purchases.models import PurchaseDocStatus, PurchaseDocType, PurchaseLineType


class PurchaseLineCreate(BaseModel):
    line_type: PurchaseLineType = PurchaseLineType.ITEM
    item_code: str | None = Field(default=None, max_length=40)
    fa_code: str | None = Field(default=None, max_length=40)
    gl_account_id: int | None = None
    location_code: str | None = Field(default=None, max_length=20)
    uom_code: str | None = Field(default=None, max_length=20)
    description: str = Field(default="", max_length=240)
    quantity: Decimal
    unit_cost: Decimal = Field(ge=0)

    @field_validator("quantity")
    @classmethod
    def _qty_nonzero(cls, v: Decimal) -> Decimal:
        if v == 0:
            raise ValueError("数量不能为 0（支持正数与负数折让/退回行）")
        return v
    line_discount_pct: Decimal = Field(default=Decimal("0"), ge=0, le=100)
    vat_prod_group_code: str | None = Field(default=None, max_length=20)
    lot_no: str | None = Field(default=None, max_length=60)
    serial_no: str | None = Field(default=None, max_length=60)
    applies_to_item_entry_no: int | None = None


class PurchaseDocumentCreate(BaseModel):
    document_type: PurchaseDocType = PurchaseDocType.ORDER
    document_no: str | None = Field(default=None, max_length=40)
    vendor_code: str = Field(min_length=1, max_length=40)
    vendor_invoice_no: str = Field(default="", max_length=60)
    order_date: date
    posting_date: date | None = None
    due_date: date | None = None
    vat_bus_group_code: str | None = Field(default=None, max_length=20)
    prices_include_vat: bool = False
    invoice_discount_pct: Decimal = Field(default=Decimal("0"), ge=0, le=100)
    invoice_discount_amount_lcy: Decimal = Field(default=Decimal("0"), ge=0)
    wht_tax_type_code: str | None = Field(default=None, max_length=30)
    applies_to_doc_no: str | None = Field(default=None, max_length=40)
    prepayment_pct: Decimal = Field(default=Decimal("0"), ge=0, le=100)
    over_receipt_tolerance_pct: Decimal = Field(default=Decimal("0"), ge=0, le=100)
    auto_price: bool = False
    description: str = Field(default="", max_length=240)
    lines: list[PurchaseLineCreate] = Field(min_length=1)


class PurchaseDocumentUpdate(BaseModel):
    vendor_invoice_no: str | None = Field(default=None, max_length=60)
    posting_date: date | None = None
    due_date: date | None = None
    vat_bus_group_code: str | None = Field(default=None, max_length=20)
    prices_include_vat: bool | None = None
    invoice_discount_pct: Decimal | None = Field(default=None, ge=0, le=100)
    invoice_discount_amount_lcy: Decimal | None = Field(default=None, ge=0)
    wht_tax_type_code: str | None = Field(default=None, max_length=30)
    applies_to_doc_no: str | None = Field(default=None, max_length=40)
    prepayment_pct: Decimal | None = Field(default=None, ge=0, le=100)
    over_receipt_tolerance_pct: Decimal | None = Field(default=None, ge=0, le=100)
    description: str | None = Field(default=None, max_length=240)
    lines: list[PurchaseLineCreate] | None = None


class PurchaseLineOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    line_no: int
    line_type: str
    item_code: str | None
    fa_code: str | None
    gl_account_id: int | None
    location_code: str | None
    uom_code: str | None
    description: str
    quantity: Decimal
    unit_cost: Decimal
    line_discount_pct: Decimal
    line_discount_amount_lcy: Decimal
    line_amount: Decimal
    vat_prod_group_code: str | None
    non_deductible_vat_amount_lcy: Decimal
    lot_no: str | None
    serial_no: str | None
    quantity_received: Decimal
    quantity_invoiced: Decimal
    qty_to_receive: Decimal
    qty_to_invoice: Decimal
    receipt_item_entry_no: int | None
    receipt_no: str | None
    receipt_line_no: int | None
    applies_to_item_entry_no: int | None
    quantity_ordered: Decimal = Decimal("0")
    blanket_order_no: str | None = None
    blanket_order_line_no: int | None = None


class PurchaseDocumentOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    document_type: str
    document_no: str
    vendor_code: str
    vendor_invoice_no: str
    order_date: date
    posting_date: date
    due_date: date | None
    currency_code: str
    vat_bus_group_code: str | None
    prices_include_vat: bool
    invoice_discount_pct: Decimal
    invoice_discount_amount_lcy: Decimal
    wht_tax_type_code: str | None
    wht_amount_lcy: Decimal
    non_deductible_vat_lcy: Decimal
    applies_to_doc_no: str | None = None
    prepayment_pct: Decimal = Decimal("0")
    prepayment_invoiced_lcy: Decimal = Decimal("0")
    prepayment_deducted_lcy: Decimal = Decimal("0")
    last_prepmt_invoice_no: str | None = None
    over_receipt_tolerance_pct: Decimal = Decimal("0")
    blanket_order_no: str | None = None
    status: str
    source_quote_no: str | None
    last_receipt_no: str | None
    last_invoice_no: str | None
    description: str
    subtotal_lcy: Decimal
    tax_amount_lcy: Decimal
    total_amount_lcy: Decimal
    created_by: str
    created_at: datetime
    lines: list[PurchaseLineOut]


class PurchasePostIn(BaseModel):
    posting_date: date | None = None
    receive: bool = True
    invoice: bool = True
    vendor_invoice_no: str | None = Field(default=None, max_length=60)
    # 按行号指定本次收货/开票数量（缺省为剩余可收/可开全量）
    qty_to_receive_overrides: dict[int, Decimal] | None = None
    qty_to_invoice_overrides: dict[int, Decimal] | None = None
    # 开票时允许按行号覆盖实际单价（测试发票价差与暂估转正）
    unit_cost_overrides: dict[int, Decimal] | None = None
    invoice_unit_cost_overrides: dict[int, Decimal] | None = None
    auto_apply_credit: bool = False
    applies_to_doc_no: str | None = Field(default=None, max_length=40)
    dimensions: dict[str, str] | None = None


class PurchasePostOut(BaseModel):
    document: PurchaseDocumentOut
    document_no: str
    status: str
    gl_transaction_no: int | None = None
    gl_transaction_nos: list[int] = Field(default_factory=list)
    posted_receipt_no: str | None = None
    posted_invoice_no: str | None = None
    posted_credit_memo_no: str | None = None
    received_item_entry_nos: list[int] = Field(default_factory=list)
    vendor_ledger_entry_no: int | None = None
    vat_entry_nos: list[int] = Field(default_factory=list)
    wht_entry_no: int | None = None
    subtotal_lcy: Decimal
    invoice_discount_lcy: Decimal = Decimal("0")
    tax_amount_lcy: Decimal
    non_deductible_vat_lcy: Decimal = Decimal("0")
    wht_amount_lcy: Decimal = Decimal("0")
    total_amount_lcy: Decimal
    prepayment_deducted_lcy: Decimal = Decimal("0")
    net_payable_lcy: Decimal = Decimal("0")
    applied_entry_no: int | None = None
    applied_amount_lcy: Decimal = Decimal("0")


class PreviewGlLineOut(BaseModel):
    account_id: int
    amount: Decimal
    description: str
    document_no: str
    source_code: str


class PurchasePreviewOut(BaseModel):
    document_no: str
    simulated_status: str
    gl_lines: list[PreviewGlLineOut]
    total_debit_lcy: Decimal
    total_credit_lcy: Decimal
    balanced: bool
    vat_entry_count: int
    has_wht_entry: bool
    inventory_entry_count: int
    vendor_payable_lcy: Decimal
    subtotal_lcy: Decimal
    invoice_discount_lcy: Decimal
    tax_amount_lcy: Decimal
    non_deductible_vat_lcy: Decimal
    wht_amount_lcy: Decimal
    total_amount_lcy: Decimal


class GetReceiptLinesIn(BaseModel):
    receipt_nos: list[str] = Field(min_length=1)


class UndoReceiptIn(BaseModel):
    posting_date: date | None = None
    line_nos: list[int] | None = None
    reason: str = Field(default="", max_length=200)


class UndoReceiptOut(BaseModel):
    receipt_no: str
    gl_transaction_no: int | None
    reversed_line_nos: list[int]
    reversed_item_entry_nos: list[int]


# ---------------------------------------------------------------------------
# Posted Archive DTOs
# ---------------------------------------------------------------------------


class PostedPurchaseReceiptLineOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    line_no: int
    order_no: str | None
    order_line_no: int | None
    item_code: str
    location_code: str
    uom_code: str | None
    description: str
    quantity: Decimal
    quantity_invoiced: Decimal
    unit_cost: Decimal
    vat_prod_group_code: str | None
    item_ledger_entry_no: int | None
    is_correction: bool
    undone: bool


class PostedPurchaseReceiptOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    receipt_no: str
    order_no: str | None
    vendor_code: str
    posting_date: date
    gl_transaction_no: int | None
    description: str
    created_by: str
    created_at: datetime
    lines: list[PostedPurchaseReceiptLineOut]


class PostedPurchaseInvoiceLineOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    line_no: int
    line_type: str
    item_code: str | None
    fa_code: str | None
    gl_account_id: int | None
    location_code: str | None
    description: str
    quantity: Decimal
    unit_cost: Decimal
    line_discount_lcy: Decimal
    invoice_discount_lcy: Decimal
    net_amount_lcy: Decimal
    vat_amount_lcy: Decimal
    non_deductible_vat_lcy: Decimal
    receipt_no: str | None
    receipt_line_no: int | None


class PostedPurchaseInvoiceOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    invoice_no: str
    source_document_no: str
    vendor_code: str
    vendor_invoice_no: str
    posting_date: date
    due_date: date | None
    currency_code: str
    subtotal_lcy: Decimal
    invoice_discount_lcy: Decimal
    tax_amount_lcy: Decimal
    non_deductible_vat_lcy: Decimal
    wht_amount_lcy: Decimal
    total_amount_lcy: Decimal
    net_payable_lcy: Decimal
    gl_transaction_no: int | None
    vendor_ledger_entry_no: int | None
    is_prepayment: bool = False
    prepayment_deducted_lcy: Decimal = Decimal("0")
    cancelled: bool = False
    cancelled_by_cm_no: str | None = None
    description: str
    created_by: str
    created_at: datetime
    lines: list[PostedPurchaseInvoiceLineOut]


class PostedPurchaseCrMemoLineOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    line_no: int
    line_type: str
    item_code: str | None
    fa_code: str | None
    gl_account_id: int | None
    location_code: str | None
    description: str
    quantity: Decimal
    unit_cost: Decimal
    net_amount_lcy: Decimal
    vat_amount_lcy: Decimal


class PostedPurchaseCrMemoOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    credit_memo_no: str
    source_document_no: str
    vendor_code: str
    vendor_cr_memo_no: str
    posting_date: date
    currency_code: str
    subtotal_lcy: Decimal
    tax_amount_lcy: Decimal
    total_amount_lcy: Decimal
    gl_transaction_no: int | None
    vendor_ledger_entry_no: int | None
    description: str
    created_by: str
    created_at: datetime
    lines: list[PostedPurchaseCrMemoLineOut]


# ---------------------------------------------------------------------------
# P0 Financial Closure DTOs (Copy Document / Prepayment / Cancel & Correct)
# ---------------------------------------------------------------------------


class PurchaseCopyDocumentIn(BaseModel):
    source_type: Literal["draft", "posted_invoice", "posted_credit_memo", "posted_receipt"]
    source_document_no: str = Field(min_length=1, max_length=40)
    target_document_type: PurchaseDocType = PurchaseDocType.ORDER
    target_document_no: str | None = Field(default=None, max_length=40)
    vendor_code: str | None = Field(default=None, max_length=40)
    order_date: date | None = None
    posting_date: date | None = None
    include_header: bool = True


class PurchasePrepaymentPostIn(BaseModel):
    posting_date: date | None = None
    vendor_invoice_no: str | None = Field(default=None, max_length=60)
    vat_prod_group_code: str | None = Field(default=None, max_length=20)
    dimensions: dict[str, str] | None = None


class PurchasePrepaymentPostOut(BaseModel):
    order_no: str
    posted_document_no: str
    is_credit_memo: bool = False
    gl_transaction_no: int
    vendor_ledger_entry_no: int
    vat_entry_nos: list[int] = Field(default_factory=list)
    prepayment_net_lcy: Decimal
    prepayment_vat_lcy: Decimal
    prepayment_gross_lcy: Decimal
    order_prepayment_invoiced_lcy: Decimal
    applied_entry_no: int | None = None
    applied_amount_lcy: Decimal = Decimal("0")


class CancelPostedPurchaseInvoiceIn(BaseModel):
    posting_date: date | None = None
    reason: str = Field(default="", max_length=200)
    dimensions: dict[str, str] | None = None


class CancelPostedPurchaseInvoiceOut(BaseModel):
    cancelled_invoice_no: str
    credit_memo_no: str
    gl_transaction_no: int | None
    vendor_ledger_entry_no: int | None
    applied_entry_no: int | None = None
    applied_amount_lcy: Decimal = Decimal("0")
    correction_draft: PurchaseDocumentOut | None = None


# ---------------------------------------------------------------------------
# P1 Supply Chain & Pricing DTOs
# ---------------------------------------------------------------------------


class PurchasePriceCreate(BaseModel):
    vendor_code: str | None = Field(default=None, max_length=40)
    item_code: str = Field(min_length=1, max_length=40)
    uom_code: str | None = Field(default=None, max_length=20)
    min_quantity: Decimal = Field(default=Decimal("0"), ge=0)
    starting_date: date | None = None
    ending_date: date | None = None
    unit_cost: Decimal = Field(ge=0)


class PurchasePriceOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    vendor_code: str | None
    item_code: str
    uom_code: str | None
    min_quantity: Decimal
    starting_date: date | None
    ending_date: date | None
    unit_cost: Decimal


class PurchaseLineDiscountCreate(BaseModel):
    vendor_code: str | None = Field(default=None, max_length=40)
    item_code: str = Field(min_length=1, max_length=40)
    min_quantity: Decimal = Field(default=Decimal("0"), ge=0)
    starting_date: date | None = None
    ending_date: date | None = None
    discount_pct: Decimal = Field(ge=0, le=100)


class PurchaseLineDiscountOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    vendor_code: str | None
    item_code: str
    min_quantity: Decimal
    starting_date: date | None
    ending_date: date | None
    discount_pct: Decimal


class PurchaseInvoiceDiscountCreate(BaseModel):
    vendor_code: str = Field(min_length=1, max_length=40)
    min_amount_lcy: Decimal = Field(default=Decimal("0"), ge=0)
    discount_pct: Decimal = Field(ge=0, le=100)


class PurchaseInvoiceDiscountOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    vendor_code: str
    min_amount_lcy: Decimal
    discount_pct: Decimal


class PurchasePriceResolveIn(BaseModel):
    vendor_code: str = Field(min_length=1, max_length=40)
    item_code: str = Field(min_length=1, max_length=40)
    quantity: Decimal = Field(gt=0)
    as_of_date: date
    uom_code: str | None = None


class PurchasePriceResolveOut(BaseModel):
    vendor_code: str
    item_code: str
    resolved_unit_cost: Decimal | None
    resolved_line_discount_pct: Decimal


class InvoiceDiscountApplyOut(BaseModel):
    document_no: str
    invoice_discount_pct: Decimal
    invoice_discount_amount_lcy: Decimal


class MakeOrderFromBlanketIn(BaseModel):
    order_date: date | None = None
    posting_date: date | None = None
    qty_overrides: dict[int, Decimal] | None = None


class CombineReceiptsIn(BaseModel):
    posting_date: date
    vendor_code: str | None = Field(default=None, max_length=40)
    receipt_nos: list[str] | None = None
    auto_post: bool = False


class CombineReceiptsOut(BaseModel):
    created_invoice_count: int
    posted_invoice_nos: list[str] = Field(default_factory=list)
    documents: list[PurchaseDocumentOut] = Field(default_factory=list)


class PurchaseStatisticsOut(BaseModel):
    document_no: str
    document_type: str
    status: str
    line_count: int
    qty_ordered: Decimal
    qty_received: Decimal
    qty_invoiced: Decimal
    subtotal_before_discount_lcy: Decimal
    line_discount_lcy: Decimal
    invoice_discount_lcy: Decimal
    net_excl_vat_lcy: Decimal
    estimated_vat_lcy: Decimal
    estimated_non_deductible_vat_lcy: Decimal
    estimated_wht_lcy: Decimal
    total_incl_vat_lcy: Decimal
    prepayment_invoiced_lcy: Decimal
    prepayment_deducted_lcy: Decimal
    estimated_net_payable_lcy: Decimal
