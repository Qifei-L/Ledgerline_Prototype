"""存货子账 Pydantic v2 请求与响应模型。"""

from __future__ import annotations

from datetime import date, datetime
from decimal import Decimal

from pydantic import BaseModel, ConfigDict, Field

from app.modules.inventory.models import (
    AllocationBasis,
    CostingMethod,
    ItemLedgerEntryType,
    ItemType,
    TrackingPolicy,
    ValueEntryType,
)


# ---------------------------------------------------------------------------
# Location / Posting Group / Posting Setup
# ---------------------------------------------------------------------------


class LocationCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=100)
    address: str = Field(default="", max_length=240)
    use_as_in_transit: bool = False
    allow_negative_stock: bool = False
    blocked: bool = False


class LocationUpdate(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=100)
    address: str | None = Field(default=None, max_length=240)
    use_as_in_transit: bool | None = None
    allow_negative_stock: bool | None = None
    blocked: bool | None = None


class LocationOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    name: str
    address: str
    use_as_in_transit: bool
    allow_negative_stock: bool
    blocked: bool
    created_at: datetime
    updated_at: datetime


class InventoryPostingGroupUpsert(BaseModel):
    code: str = Field(..., min_length=1, max_length=20)
    name: str = Field(..., min_length=1, max_length=100)
    inventory_account_id: int
    cogs_account_id: int
    adjustment_account_id: int
    variance_account_id: int | None = None
    interim_account_id: int | None = None


class InventoryPostingGroupOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    name: str
    inventory_account_id: int
    cogs_account_id: int
    adjustment_account_id: int
    variance_account_id: int | None
    interim_account_id: int | None
    created_at: datetime
    updated_at: datetime


class InventoryPostingSetupUpsert(BaseModel):
    location_code: str = Field(..., min_length=1, max_length=20)
    inv_posting_group_code: str = Field(..., min_length=1, max_length=20)
    inventory_account_id: int
    cogs_account_id: int | None = None
    adjustment_account_id: int | None = None
    variance_account_id: int | None = None
    interim_account_id: int | None = None


class InventoryPostingSetupOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    location_code: str
    inv_posting_group_code: str
    inventory_account_id: int
    cogs_account_id: int | None
    adjustment_account_id: int | None
    variance_account_id: int | None
    interim_account_id: int | None


# ---------------------------------------------------------------------------
# Item & Item Unit of Measure
# ---------------------------------------------------------------------------


class ItemUomUpsert(BaseModel):
    uom_code: str = Field(..., min_length=1, max_length=20)
    qty_per_base_uom: Decimal = Field(..., gt=0)


class ItemUomOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    item_code: str
    uom_code: str
    qty_per_base_uom: Decimal


class ItemCreate(BaseModel):
    code: str = Field(..., min_length=1, max_length=40)
    name: str = Field(..., min_length=1, max_length=140)
    description: str = Field(default="", max_length=300)
    item_type: ItemType = ItemType.INVENTORY
    base_uom_code: str = Field(..., min_length=1, max_length=20)
    costing_method: CostingMethod = CostingMethod.FIFO
    standard_cost: Decimal = Field(default=Decimal("0"), ge=0)
    unit_price: Decimal = Field(default=Decimal("0"), ge=0)
    inv_posting_group_code: str | None = Field(default=None, max_length=20)
    vat_prod_group_code: str | None = Field(default=None, max_length=20)
    tracking_policy: TrackingPolicy = TrackingPolicy.NONE
    reorder_point: Decimal = Field(default=Decimal("0"), ge=0)
    blocked: bool = False


class ItemUpdate(BaseModel):
    name: str | None = Field(default=None, min_length=1, max_length=140)
    description: str | None = Field(default=None, max_length=300)
    costing_method: CostingMethod | None = None
    standard_cost: Decimal | None = Field(default=None, ge=0)
    unit_price: Decimal | None = Field(default=None, ge=0)
    inv_posting_group_code: str | None = Field(default=None, max_length=20)
    vat_prod_group_code: str | None = Field(default=None, max_length=20)
    tracking_policy: TrackingPolicy | None = None
    reorder_point: Decimal | None = Field(default=None, ge=0)
    blocked: bool | None = None


class ItemOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    code: str
    name: str
    description: str
    item_type: ItemType
    base_uom_code: str
    costing_method: CostingMethod
    standard_cost: Decimal
    unit_cost: Decimal
    unit_price: Decimal
    inv_posting_group_code: str | None
    vat_prod_group_code: str | None
    tracking_policy: TrackingPolicy
    reorder_point: Decimal
    blocked: bool
    created_at: datetime
    updated_at: datetime


# ---------------------------------------------------------------------------
# Posting Requests & Ledger Outputs (BC Item Journal / Transfer / Item Charge / Reval)
# ---------------------------------------------------------------------------


class ItemJournalPostIn(BaseModel):
    posting_date: date
    entry_type: ItemLedgerEntryType
    document_type: str = "item_journal"
    document_no: str | None = None
    item_code: str = Field(..., min_length=1, max_length=40)
    location_code: str = Field(..., min_length=1, max_length=20)
    uom_code: str | None = Field(default=None, max_length=20)
    quantity: Decimal = Field(..., gt=0)
    unit_cost: Decimal | None = Field(default=None, ge=0)
    offset_gl_account_id: int | None = None
    expected_cost: bool = False
    lot_no: str | None = Field(default=None, max_length=60)
    serial_no: str | None = Field(default=None, max_length=60)
    expiration_date: date | None = None
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class TransferPostIn(BaseModel):
    posting_date: date
    document_no: str | None = None
    item_code: str = Field(..., min_length=1, max_length=40)
    from_location_code: str = Field(..., min_length=1, max_length=20)
    to_location_code: str = Field(..., min_length=1, max_length=20)
    uom_code: str | None = Field(default=None, max_length=20)
    quantity: Decimal = Field(..., gt=0)
    lot_no: str | None = Field(default=None, max_length=60)
    serial_no: str | None = Field(default=None, max_length=60)
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class ItemChargePostIn(BaseModel):
    """BC Item Charge (落地成本分摊：运费/关税/保险按数量或金额分摊到指定入库成本层)。"""

    posting_date: date
    document_no: str | None = None
    item_charge_code: str = Field(default="LANDED_COST", min_length=1, max_length=40)
    total_charge_amount: Decimal = Field(..., description="分摊金额（正数为增加落地成本，负数为红字冲回/贷项调减）")
    offset_gl_account_id: int
    allocation_basis: AllocationBasis = AllocationBasis.AMOUNT
    target_inbound_entry_nos: list[int] = Field(..., min_length=1)
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class RevaluationPostIn(BaseModel):
    """BC Revaluation Journal（存货重估/跌价准备调整指定未核销入库层单位成本）。"""

    posting_date: date
    document_no: str | None = None
    target_inbound_entry_no: int
    new_unit_cost: Decimal = Field(..., ge=0)
    offset_gl_account_id: int | None = None
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class ExpectedCostFinalizeIn(BaseModel):
    """BC Expected Cost -> Actual Cost 发票确认转正（冲销暂估并按发票实际成本入账）。"""

    posting_date: date
    document_no: str | None = None
    target_entry_no: int
    invoiced_quantity: Decimal = Field(..., gt=0)
    actual_unit_cost: Decimal = Field(..., ge=0)
    offset_gl_account_id: int
    interim_gl_account_id: int | None = None
    auto_adjust_cost: bool = False
    description: str = Field(default="", max_length=240)
    dimensions: dict[str, str] = Field(default_factory=dict)


class AdjustCostIn(BaseModel):
    """BC Adjust Cost - Item Entries（事后成本调整引擎，自动沿核销与调拨链补差并同步总账）。"""

    posting_date: date
    item_code: str | None = Field(default=None, max_length=40)
    document_no: str | None = None
    description: str = Field(default="Adjust Cost - Item Entries", max_length=240)


class AdjustCostReportOut(BaseModel):
    posting_date: date
    adjusted_applications: int
    adjusted_value_entries: int
    total_cost_delta_lcy: Decimal
    gl_transaction_nos: list[int]


class ItemLedgerEntryOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    entry_no: int
    posting_date: date
    entry_type: ItemLedgerEntryType
    document_type: str
    document_no: str
    item_code: str
    location_code: str
    uom_code: str
    quantity: Decimal
    base_uom_code: str
    base_quantity: Decimal
    remaining_quantity: Decimal
    invoiced_quantity: Decimal
    positive: bool
    open: bool
    completely_invoiced: bool
    lot_no: str | None
    serial_no: str | None
    expiration_date: date | None
    unit_cost: Decimal
    cost_amount_actual: Decimal
    cost_amount_expected: Decimal
    gl_transaction_no: int | None
    description: str


class ItemValueEntryOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    entry_no: int
    item_ledger_entry_no: int
    posting_date: date
    entry_type: ValueEntryType
    document_no: str
    item_code: str
    location_code: str
    item_charge_code: str | None
    expected_cost: bool
    valued_quantity: Decimal
    invoiced_quantity: Decimal
    cost_amount_actual: Decimal
    cost_amount_expected: Decimal
    cost_posted_to_gl: Decimal
    gl_transaction_no: int | None
    description: str


class ItemApplicationOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    entry_no: int
    inbound_item_entry_no: int
    outbound_item_entry_no: int
    posting_date: date
    quantity: Decimal
    applied_cost_lcy: Decimal


class InventoryPostOut(BaseModel):
    gl_transaction_no: int | None
    ledger_entries: list[ItemLedgerEntryOut]
    value_entries: list[ItemValueEntryOut]
    applications: list[ItemApplicationOut] = Field(default_factory=list)


class StockBalanceRowOut(BaseModel):
    item_code: str
    item_name: str
    location_code: str
    base_uom_code: str
    costing_method: CostingMethod
    on_hand_qty: Decimal
    inventory_value_lcy: Decimal
    average_unit_cost: Decimal


class InventoryGlTieRowOut(BaseModel):
    inventory_account_id: int
    subledger_value_lcy: Decimal
    gl_balance_lcy: Decimal
    difference_lcy: Decimal
    tied: bool


class InventoryValuationReportOut(BaseModel):
    as_of_date: date
    total_qty: Decimal
    total_value_lcy: Decimal
    rows: list[StockBalanceRowOut]
    gl_tie: list[InventoryGlTieRowOut]
