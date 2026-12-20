"""销售模块 Pydantic v2 DTO（含分批发运/开票、Get Shipment Lines、Undo Shipment、Preview Posting）。"""

from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal

from typing import Literal

from pydantic import BaseModel, ConfigDict, Field, field_validator

from app.modules.sales.models import SalesDocStatus, SalesDocType, SalesLineType


class SalesLineCreate(BaseModel):
    line_type: SalesLineType = SalesLineType.ITEM
    item_code: str | None = Field(default=None, max_length=40)
    fa_code: str | None = Field(default=None, max_length=40)
    gl_account_id: int | None = None
    location_code: str | None = Field(default=None, max_length=20)
    uom_code: str | None = Field(default=None, max_length=20)
    description: str = Field(default="", max_length=240)
    quantity: Decimal
    unit_price: Decimal = Field(ge=0)

    @field_validator("quantity")
    @classmethod
    def _qty_nonzero(cls, v: Decimal) -> Decimal:
        if v == 0:
            raise ValueError("数量不能为 0（支持正数与负数折让/退货行）")
        return v
    line_discount_pct: Decimal = Field(default=Decimal("0"), ge=0, le=100)
    vat_prod_group_code: str | None = Field(default=None, max_length=20)
    lot_no: str | None = Field(default=None, max_length=60)
    serial_no: str | None = Field(default=None, max_length=60)
    applies_to_item_entry_no: int | None = None


class SalesDocumentCreate(BaseModel):
    document_type: SalesDocType = SalesDocType.ORDER
    document_no: str | None = Field(default=None, max_length=40)
    customer_code: str = Field(min_length=1, max_length=40)
    external_document_no: str = Field(default="", max_length=60)
    order_date: date
    posting_date: date | None = None
    due_date: date | None = None
    vat_bus_group_code: str | None = Field(default=None, max_length=20)
    prices_include_vat: bool = False
    invoice_discount_pct: Decimal = Field(default=Decimal("0"), ge=0, le=100)
    invoice_discount_amount_lcy: Decimal = Field(default=Decimal("0"), ge=0)
    applies_to_doc_no: str | None = Field(default=None, max_length=40)
    prepayment_pct: Decimal = Field(default=Decimal("0"), ge=0, le=100)
    auto_price: bool = False
    description: str = Field(default="", max_length=240)
    lines: list[SalesLineCreate] = Field(min_length=1)


class SalesDocumentUpdate(BaseModel):
    external_document_no: str | None = Field(default=None, max_length=60)
    posting_date: date | None = None
    due_date: date | None = None
    vat_bus_group_code: str | None = Field(default=None, max_length=20)
    prices_include_vat: bool | None = None
    invoice_discount_pct: Decimal | None = Field(default=None, ge=0, le=100)
    invoice_discount_amount_lcy: Decimal | None = Field(default=None, ge=0)
    applies_to_doc_no: str | None = Field(default=None, max_length=40)
    prepayment_pct: Decimal | None = Field(default=None, ge=0, le=100)
    description: str | None = Field(default=None, max_length=240)
    lines: list[SalesLineCreate] | None = None


class SalesLineOut(BaseModel):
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
    unit_price: Decimal
    line_discount_pct: Decimal
    line_discount_amount_lcy: Decimal
    line_amount: Decimal
    vat_prod_group_code: str | None
    lot_no: str | None
    serial_no: str | None
    quantity_shipped: Decimal
    quantity_invoiced: Decimal
    qty_to_ship: Decimal
    qty_to_invoice: Decimal
    shipment_item_entry_no: int | None
    shipment_no: str | None
    shipment_line_no: int | None
    applies_to_item_entry_no: int | None
    quantity_ordered: Decimal = Decimal("0")
    blanket_order_no: str | None = None
    blanket_order_line_no: int | None = None


class SalesDocumentOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    document_type: str
    document_no: str
    customer_code: str
    external_document_no: str
    order_date: date
    posting_date: date
    due_date: date | None
    currency_code: str
    vat_bus_group_code: str | None
    prices_include_vat: bool
    invoice_discount_pct: Decimal
    invoice_discount_amount_lcy: Decimal
    applies_to_doc_no: str | None = None
    prepayment_pct: Decimal = Decimal("0")
    prepayment_invoiced_lcy: Decimal = Decimal("0")
    prepayment_deducted_lcy: Decimal = Decimal("0")
    last_prepmt_invoice_no: str | None = None
    status: str
    source_quote_no: str | None
    blanket_order_no: str | None = None
    last_shipment_no: str | None
    last_invoice_no: str | None
    description: str
    subtotal_lcy: Decimal
    tax_amount_lcy: Decimal
    total_amount_lcy: Decimal
    net_receivable_lcy: Decimal = Decimal("0")
    applied_entry_no: int | None = None
    applied_amount_lcy: Decimal = Decimal("0")
    created_by: str
    created_at: datetime
    lines: list[SalesLineOut]


class SalesPostIn(BaseModel):
    posting_date: date | None = None
    ship: bool = True
    invoice: bool = True
    external_document_no: str | None = Field(default=None, max_length=60)
    qty_to_ship_overrides: dict[int, Decimal] | None = None
    qty_to_invoice_overrides: dict[int, Decimal] | None = None
    unit_price_overrides: dict[int, Decimal] | None = None
    applies_to_doc_no: str | None = Field(default=None, max_length=40)
    dimensions: dict[str, str] | None = None


class SalesPostOut(BaseModel):
    document: SalesDocumentOut
    document_no: str
    status: str
    gl_transaction_no: int | None = None
    gl_transaction_nos: list[int] = Field(default_factory=list)
    posted_shipment_no: str | None = None
    posted_invoice_no: str | None = None
    posted_credit_memo_no: str | None = None
    shipped_item_entry_nos: list[int] = Field(default_factory=list)
    customer_ledger_entry_no: int | None = None
    vat_entry_nos: list[int] = Field(default_factory=list)
    subtotal_lcy: Decimal
    invoice_discount_lcy: Decimal = Decimal("0")
    tax_amount_lcy: Decimal
    total_amount_lcy: Decimal
    prepayment_deducted_lcy: Decimal = Decimal("0")
    net_receivable_lcy: Decimal = Decimal("0")
    applied_entry_no: int | None = None
    applied_amount_lcy: Decimal = Decimal("0")


class SalesPreviewGlLineOut(BaseModel):
    account_id: int
    amount: Decimal
    description: str
    document_no: str
    source_code: str


class SalesPreviewOut(BaseModel):
    document_no: str
    simulated_status: str
    gl_lines: list[SalesPreviewGlLineOut]
    total_debit_lcy: Decimal
    total_credit_lcy: Decimal
    balanced: bool
    vat_entry_count: int
    inventory_entry_count: int
    customer_receivable_lcy: Decimal
    subtotal_lcy: Decimal
    invoice_discount_lcy: Decimal
    tax_amount_lcy: Decimal
    total_amount_lcy: Decimal


class GetShipmentLinesIn(BaseModel):
    shipment_nos: list[str] = Field(min_length=1)


class UndoShipmentIn(BaseModel):
    posting_date: date | None = None
    line_nos: list[int] | None = None
    reason: str = Field(default="", max_length=200)


class UndoShipmentOut(BaseModel):
    shipment_no: str
    gl_transaction_no: int | None
    reversed_line_nos: list[int]
    reversed_item_entry_nos: list[int]


# ---------------------------------------------------------------------------
# Posted Archive DTOs
# ---------------------------------------------------------------------------


class PostedSalesShipmentLineOut(BaseModel):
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
    unit_price: Decimal
    vat_prod_group_code: str | None
    item_ledger_entry_no: int | None
    is_correction: bool
    undone: bool


class PostedSalesShipmentOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    shipment_no: str
    order_no: str | None
    customer_code: str
    posting_date: date
    gl_transaction_no: int | None
    description: str
    created_by: str
    created_at: datetime
    lines: list[PostedSalesShipmentLineOut]


class PostedSalesInvoiceLineOut(BaseModel):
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
    unit_price: Decimal
    line_discount_lcy: Decimal
    invoice_discount_lcy: Decimal
    net_amount_lcy: Decimal
    vat_amount_lcy: Decimal
    shipment_no: str | None
    shipment_line_no: int | None


class PostedSalesInvoiceOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    invoice_no: str
    source_document_no: str
    customer_code: str
    external_document_no: str
    posting_date: date
    due_date: date | None
    currency_code: str
    subtotal_lcy: Decimal
    invoice_discount_lcy: Decimal
    tax_amount_lcy: Decimal
    total_amount_lcy: Decimal
    gl_transaction_no: int | None
    customer_ledger_entry_no: int | None
    is_prepayment: bool = False
    prepayment_deducted_lcy: Decimal = Decimal("0")
    cancelled: bool = False
    cancelled_by_cm_no: str | None = None
    description: str
    created_by: str
    created_at: datetime
    lines: list[PostedSalesInvoiceLineOut]


class PostedSalesCrMemoLineOut(BaseModel):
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
    unit_price: Decimal
    net_amount_lcy: Decimal
    vat_amount_lcy: Decimal


class PostedSalesCrMemoOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    credit_memo_no: str
    source_document_no: str
    customer_code: str
    external_document_no: str
    posting_date: date
    currency_code: str
    subtotal_lcy: Decimal
    tax_amount_lcy: Decimal
    total_amount_lcy: Decimal
    gl_transaction_no: int | None
    customer_ledger_entry_no: int | None
    description: str
    created_by: str
    created_at: datetime
    lines: list[PostedSalesCrMemoLineOut]


# ---------------------------------------------------------------------------
# P0 Financial Closure DTOs (Copy Document / Prepayment / Cancel & Correct)
# ---------------------------------------------------------------------------


class SalesCopyDocumentIn(BaseModel):
    source_type: Literal["draft", "posted_invoice", "posted_credit_memo", "posted_shipment"]
    source_document_no: str = Field(min_length=1, max_length=40)
    target_document_type: SalesDocType = SalesDocType.ORDER
    target_document_no: str | None = Field(default=None, max_length=40)
    customer_code: str | None = Field(default=None, max_length=40)
    order_date: date | None = None
    posting_date: date | None = None
    include_header: bool = True


class SalesPrepaymentPostIn(BaseModel):
    posting_date: date | None = None
    external_document_no: str | None = Field(default=None, max_length=60)
    vat_prod_group_code: str | None = Field(default=None, max_length=20)
    dimensions: dict[str, str] | None = None


class SalesPrepaymentPostOut(BaseModel):
    order_no: str
    posted_document_no: str
    is_credit_memo: bool = False
    gl_transaction_no: int
    customer_ledger_entry_no: int
    vat_entry_nos: list[int] = Field(default_factory=list)
    prepayment_net_lcy: Decimal
    prepayment_vat_lcy: Decimal
    prepayment_gross_lcy: Decimal
    order_prepayment_invoiced_lcy: Decimal
    applied_entry_no: int | None = None
    applied_amount_lcy: Decimal = Decimal("0")


class CancelPostedSalesInvoiceIn(BaseModel):
    posting_date: date | None = None
    reason: str = Field(default="", max_length=200)
    dimensions: dict[str, str] | None = None


class CancelPostedSalesInvoiceOut(BaseModel):
    cancelled_invoice_no: str
    credit_memo_no: str
    gl_transaction_no: int | None
    customer_ledger_entry_no: int | None
    applied_entry_no: int | None = None
    applied_amount_lcy: Decimal = Decimal("0")
    correction_draft: SalesDocumentOut | None = None


# ---------------------------------------------------------------------------
# P1 Supply Chain & Pricing DTOs
# ---------------------------------------------------------------------------


class CustomerPriceGroupUpsert(BaseModel):
    description: str = Field(default="", max_length=200)


class CustomerPriceGroupOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    description: str


class CustomerDiscGroupUpsert(BaseModel):
    description: str = Field(default="", max_length=200)


class CustomerDiscGroupOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    description: str


class CustomerGroupAssignIn(BaseModel):
    price_group_code: str | None = Field(default=None, max_length=30)
    disc_group_code: str | None = Field(default=None, max_length=30)


class CustomerGroupAssignOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    customer_code: str
    price_group_code: str | None
    disc_group_code: str | None


class SalesPriceCreate(BaseModel):
    sales_type: Literal["customer", "price_group", "all"] = "all"
    sales_code: str | None = Field(default=None, max_length=40)
    item_code: str = Field(min_length=1, max_length=40)
    uom_code: str | None = Field(default=None, max_length=20)
    min_quantity: Decimal = Field(default=Decimal("0"), ge=0)
    starting_date: date | None = None
    ending_date: date | None = None
    unit_price: Decimal = Field(ge=0)


class SalesPriceOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    sales_type: str
    sales_code: str | None
    item_code: str
    uom_code: str | None
    min_quantity: Decimal
    starting_date: date | None
    ending_date: date | None
    unit_price: Decimal


class SalesLineDiscountCreate(BaseModel):
    sales_type: Literal["customer", "disc_group", "all"] = "all"
    sales_code: str | None = Field(default=None, max_length=40)
    item_code: str = Field(min_length=1, max_length=40)
    min_quantity: Decimal = Field(default=Decimal("0"), ge=0)
    starting_date: date | None = None
    ending_date: date | None = None
    discount_pct: Decimal = Field(ge=0, le=100)


class SalesLineDiscountOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    sales_type: str
    sales_code: str | None
    item_code: str
    min_quantity: Decimal
    starting_date: date | None
    ending_date: date | None
    discount_pct: Decimal


class SalesInvoiceDiscountCreate(BaseModel):
    customer_code: str = Field(min_length=1, max_length=40)
    min_amount_lcy: Decimal = Field(default=Decimal("0"), ge=0)
    discount_pct: Decimal = Field(ge=0, le=100)


class SalesInvoiceDiscountOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    customer_code: str
    min_amount_lcy: Decimal
    discount_pct: Decimal


class SalesPriceResolveIn(BaseModel):
    customer_code: str = Field(min_length=1, max_length=40)
    item_code: str = Field(min_length=1, max_length=40)
    quantity: Decimal = Field(gt=0)
    as_of_date: date
    uom_code: str | None = Field(default=None, max_length=20)


class SalesPriceResolveOut(BaseModel):
    customer_code: str
    item_code: str
    resolved_unit_price: Decimal | None
    resolved_line_discount_pct: Decimal


class SalesInvoiceDiscountApplyOut(BaseModel):
    document_no: str
    invoice_discount_pct: Decimal
    invoice_discount_amount_lcy: Decimal


class MakeSalesOrderFromBlanketIn(BaseModel):
    order_date: date | None = None
    posting_date: date | None = None
    qty_overrides: dict[int, Decimal] | None = None


class CombineShipmentsIn(BaseModel):
    posting_date: date
    customer_code: str | None = Field(default=None, max_length=40)
    shipment_nos: list[str] | None = None
    auto_post: bool = False


class CombineShipmentsOut(BaseModel):
    created_invoice_count: int
    posted_invoice_nos: list[str] = Field(default_factory=list)
    documents: list[SalesDocumentOut]


class SalesStatisticsOut(BaseModel):
    document_no: str
    document_type: str
    status: str
    line_count: int
    qty_ordered: Decimal
    qty_shipped: Decimal
    qty_invoiced: Decimal
    subtotal_before_discount_lcy: Decimal
    line_discount_lcy: Decimal
    invoice_discount_lcy: Decimal
    net_excl_vat_lcy: Decimal
    estimated_vat_lcy: Decimal
    total_incl_vat_lcy: Decimal
    prepayment_invoiced_lcy: Decimal
    prepayment_deducted_lcy: Decimal
    estimated_net_receivable_lcy: Decimal
