from __future__ import annotations

from datetime import date

from fastapi import APIRouter, Depends, Query, Response, status
from sqlalchemy.orm import Session

from app.infra.auth import CurrentUser, Permission, require_permission
from app.infra.db import get_db
from app.modules.tax import posting, service, settlement
from app.modules.tax.schemas import (
    StandaloneVatPostIn,
    StandaloneWhtPostIn,
    TaxCalcPreviewIn,
    TaxCalcPreviewOut,
    TaxGroupOut,
    TaxGroupUpsert,
    TaxPostedOut,
    TaxReverseIn,
    TaxSettlementCreateIn,
    TaxSettlementOut,
    TaxTypeCreate,
    TaxTypeOut,
    TaxTypeRateIn,
    TaxTypeRateOut,
    TaxTypeUpdate,
    VatEntryOut,
    VatPostingSetupOut,
    VatPostingSetupUpsert,
    VatSummaryOut,
    WhtEntryOut,
    WhtSummaryOut,
)

router = APIRouter(prefix="/api/v1/tax", tags=["Tax"])


# --- 业务过账组 / 产品过账组 ---


@router.get(
    "/bus-groups",
    response_model=list[TaxGroupOut],
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def list_bus_groups(db: Session = Depends(get_db)) -> list[TaxGroupOut]:
    return [TaxGroupOut.model_validate(r) for r in service.list_bus_groups(db)]


@router.put(
    "/bus-groups/{code}",
    response_model=TaxGroupOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def upsert_bus_group(
    code: str, payload: TaxGroupUpsert, db: Session = Depends(get_db)
) -> TaxGroupOut:
    row = service.upsert_bus_group(db, payload.model_copy(update={"code": code}))
    return TaxGroupOut.model_validate(row)


@router.delete(
    "/bus-groups/{code}",
    status_code=status.HTTP_204_NO_CONTENT,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def delete_bus_group(code: str, db: Session = Depends(get_db)) -> Response:
    service.delete_bus_group(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


@router.get(
    "/prod-groups",
    response_model=list[TaxGroupOut],
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def list_prod_groups(db: Session = Depends(get_db)) -> list[TaxGroupOut]:
    return [TaxGroupOut.model_validate(r) for r in service.list_prod_groups(db)]


@router.put(
    "/prod-groups/{code}",
    response_model=TaxGroupOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def upsert_prod_group(
    code: str, payload: TaxGroupUpsert, db: Session = Depends(get_db)
) -> TaxGroupOut:
    row = service.upsert_prod_group(db, payload.model_copy(update={"code": code}))
    return TaxGroupOut.model_validate(row)


@router.delete(
    "/prod-groups/{code}",
    status_code=status.HTTP_204_NO_CONTENT,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def delete_prod_group(code: str, db: Session = Depends(get_db)) -> Response:
    service.delete_prod_group(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 税种与生效日期历史税率 ---


@router.get(
    "/types",
    response_model=list[TaxTypeOut],
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def list_tax_types(db: Session = Depends(get_db)) -> list[TaxTypeOut]:
    return [TaxTypeOut.model_validate(r) for r in service.list_tax_types(db)]


@router.get(
    "/types/{code}",
    response_model=TaxTypeOut,
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def get_tax_type(code: str, db: Session = Depends(get_db)) -> TaxTypeOut:
    return TaxTypeOut.model_validate(service.get_tax_type(db, code))


@router.post(
    "/types",
    response_model=TaxTypeOut,
    status_code=status.HTTP_201_CREATED,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def create_tax_type(payload: TaxTypeCreate, db: Session = Depends(get_db)) -> TaxTypeOut:
    return TaxTypeOut.model_validate(service.create_tax_type(db, payload))


@router.patch(
    "/types/{code}",
    response_model=TaxTypeOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def update_tax_type(
    code: str, payload: TaxTypeUpdate, db: Session = Depends(get_db)
) -> TaxTypeOut:
    return TaxTypeOut.model_validate(service.update_tax_type(db, code, payload))


@router.delete(
    "/types/{code}",
    status_code=status.HTTP_204_NO_CONTENT,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def delete_tax_type(code: str, db: Session = Depends(get_db)) -> Response:
    service.delete_tax_type(db, code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


@router.post(
    "/types/{code}/rates",
    response_model=TaxTypeRateOut,
    status_code=status.HTTP_201_CREATED,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def add_tax_type_rate(
    code: str, payload: TaxTypeRateIn, db: Session = Depends(get_db)
) -> TaxTypeRateOut:
    return TaxTypeRateOut.model_validate(service.add_tax_type_rate(db, code, payload))


@router.delete(
    "/types/{code}/rates/{rate_id}",
    status_code=status.HTTP_204_NO_CONTENT,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def delete_tax_type_rate(code: str, rate_id: int, db: Session = Depends(get_db)) -> Response:
    service.delete_tax_type_rate(db, code, rate_id)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 增值税过账设置矩阵 ---


@router.get(
    "/posting-setups",
    response_model=list[VatPostingSetupOut],
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def list_posting_setups(db: Session = Depends(get_db)) -> list[VatPostingSetupOut]:
    return [VatPostingSetupOut.model_validate(r) for r in service.list_posting_setups(db)]


@router.get(
    "/posting-setups/{bus_code}/{prod_code}",
    response_model=VatPostingSetupOut,
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def get_posting_setup(
    bus_code: str, prod_code: str, db: Session = Depends(get_db)
) -> VatPostingSetupOut:
    return VatPostingSetupOut.model_validate(service.get_posting_setup(db, bus_code, prod_code))


@router.put(
    "/posting-setups/{bus_code}/{prod_code}",
    response_model=VatPostingSetupOut,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def upsert_posting_setup(
    bus_code: str,
    prod_code: str,
    payload: VatPostingSetupUpsert,
    db: Session = Depends(get_db),
) -> VatPostingSetupOut:
    row = service.upsert_posting_setup(
        db,
        payload.model_copy(update={"bus_group_code": bus_code, "prod_group_code": prod_code}),
    )
    return VatPostingSetupOut.model_validate(row)


@router.delete(
    "/posting-setups/{bus_code}/{prod_code}",
    status_code=status.HTTP_204_NO_CONTENT,
    dependencies=[Depends(require_permission(Permission.BOOK_SETTINGS))],
)
def delete_posting_setup(
    bus_code: str, prod_code: str, db: Session = Depends(get_db)
) -> Response:
    service.delete_posting_setup(db, bus_code, prod_code)
    return Response(status_code=status.HTTP_204_NO_CONTENT)


# --- 纯税额计算预览 ---


@router.post(
    "/calculate",
    response_model=TaxCalcPreviewOut,
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def calculate_tax_preview(
    payload: TaxCalcPreviewIn, db: Session = Depends(get_db)
) -> TaxCalcPreviewOut:
    return service.preview_tax_calculation(db, payload)


# --- 税务子账过账、查询与冲销 ---
# FIXME(arch-convergence): 禁止在前端或对外业务流中把下面两个 L3 独立过账接口（/vat-entries/post、/wht-entries/post）
# 暴露为单独的“纯税凭证窗口（窗口 ③）”！
# 架构原因：
#   1. tax 属于 L3 同级子账（与 bank / payables / receivables 平级隔离），无法合法编排银行或往来子账，
#      直接传裸 counterparty_gl_account_id 会绕过 L5 草稿审批状态机与子账统驭隔离（类似早期已隐藏的 /gl/vouchers*）。
#   2. 真实会计业务不存在脱离商业单据或记账凭证的“悬空纯税单”：
#      - 海关进口增值税单 / 附加税费单 -> 应收敛至【窗口 ① L5 purchases】（采购账单 / Item Charge 费用分摊单）；
#      - 费用报销拆税 / 手工税额调整 / 代扣代缴 WHT -> 应收敛至【窗口 ② L5 journals】（跨子账记账凭证行级税务配置）。
#   3. 当前仅保留供早期 L3 单元测试（tests/test_tax_module.py）直接驱动算税内核；后续完成 L5 tax_only / WHT
#      全面收敛后，应与旧版单账本路由一致设为 include_in_schema=False 或迁入内部 service 调用。


@router.post(
    "/vat-entries/post",
    response_model=TaxPostedOut,
    status_code=status.HTTP_201_CREATED,
)
def post_standalone_vat(
    payload: StandaloneVatPostIn,
    db: Session = Depends(get_db),
    current_user: CurrentUser = Depends(require_permission(Permission.TAX_POST)),
) -> TaxPostedOut:
    return posting.post_standalone_vat(db, payload, user_id=current_user.effective_actor())


@router.post(
    "/wht-entries/post",
    response_model=TaxPostedOut,
    status_code=status.HTTP_201_CREATED,
)
def post_standalone_wht(
    payload: StandaloneWhtPostIn,
    db: Session = Depends(get_db),
    current_user: CurrentUser = Depends(require_permission(Permission.TAX_POST)),
) -> TaxPostedOut:
    return posting.post_standalone_wht(db, payload, user_id=current_user.effective_actor())


@router.get(
    "/vat-entries",
    response_model=list[VatEntryOut],
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def list_vat_entries(
    from_date: date | None = Query(default=None),
    to_date: date | None = Query(default=None),
    direction: str | None = Query(default=None),
    open_only: bool = Query(default=False),
    db: Session = Depends(get_db),
) -> list[VatEntryOut]:
    rows = posting.list_vat_entries(
        db, from_date=from_date, to_date=to_date, direction=direction, open_only=open_only
    )
    return [VatEntryOut.model_validate(r) for r in rows]


@router.get(
    "/wht-entries",
    response_model=list[WhtEntryOut],
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def list_wht_entries(
    from_date: date | None = Query(default=None),
    to_date: date | None = Query(default=None),
    direction: str | None = Query(default=None),
    open_only: bool = Query(default=False),
    db: Session = Depends(get_db),
) -> list[WhtEntryOut]:
    rows = posting.list_wht_entries(
        db, from_date=from_date, to_date=to_date, direction=direction, open_only=open_only
    )
    return [WhtEntryOut.model_validate(r) for r in rows]


@router.post(
    "/transactions/{gl_transaction_no}/reverse",
    response_model=TaxPostedOut,
)
def reverse_tax_transaction(
    gl_transaction_no: int,
    payload: TaxReverseIn,
    db: Session = Depends(get_db),
    current_user: CurrentUser = Depends(require_permission(Permission.TAX_POST)),
) -> TaxPostedOut:
    return posting.reverse_tax_transaction(
        db, gl_transaction_no, payload, user_id=current_user.effective_actor()
    )


# --- 期末结转与申报汇总 ---


@router.post(
    "/settlements/vat",
    response_model=TaxSettlementOut,
    status_code=status.HTTP_201_CREATED,
)
def settle_vat(
    payload: TaxSettlementCreateIn,
    db: Session = Depends(get_db),
    current_user: CurrentUser = Depends(require_permission(Permission.TAX_POST)),
) -> TaxSettlementOut:
    row = settlement.settle_vat(db, payload, user_id=current_user.effective_actor())
    return TaxSettlementOut.model_validate(row)


@router.post(
    "/settlements/wht",
    response_model=TaxSettlementOut,
    status_code=status.HTTP_201_CREATED,
)
def settle_wht(
    payload: TaxSettlementCreateIn,
    db: Session = Depends(get_db),
    current_user: CurrentUser = Depends(require_permission(Permission.TAX_POST)),
) -> TaxSettlementOut:
    row = settlement.settle_wht(db, payload, user_id=current_user.effective_actor())
    return TaxSettlementOut.model_validate(row)


@router.get(
    "/settlements",
    response_model=list[TaxSettlementOut],
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def list_settlements(
    kind: str | None = Query(default=None),
    db: Session = Depends(get_db),
) -> list[TaxSettlementOut]:
    return [TaxSettlementOut.model_validate(r) for r in settlement.list_settlements(db, kind=kind)]


@router.post(
    "/settlements/{settlement_id}/reverse",
    response_model=TaxSettlementOut,
)
def reverse_settlement(
    settlement_id: int,
    payload: TaxReverseIn,
    db: Session = Depends(get_db),
    current_user: CurrentUser = Depends(require_permission(Permission.TAX_POST)),
) -> TaxSettlementOut:
    row = settlement.reverse_settlement(
        db, settlement_id, payload, user_id=current_user.effective_actor()
    )
    return TaxSettlementOut.model_validate(row)


@router.get(
    "/reports/vat-summary",
    response_model=VatSummaryOut,
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def get_vat_summary(
    from_date: date = Query(...),
    to_date: date = Query(...),
    db: Session = Depends(get_db),
) -> VatSummaryOut:
    return settlement.get_vat_summary(db, from_date=from_date, to_date=to_date)


@router.get(
    "/reports/wht-summary",
    response_model=WhtSummaryOut,
    dependencies=[Depends(require_permission(Permission.TAX_READ))],
)
def get_wht_summary(
    from_date: date = Query(...),
    to_date: date = Query(...),
    db: Session = Depends(get_db),
) -> WhtSummaryOut:
    return settlement.get_wht_summary(db, from_date=from_date, to_date=to_date)
