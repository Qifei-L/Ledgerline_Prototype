"""跨子账一般日记账原子过账引擎（对标 BC Codeunit 12 的上层编排实现，严格单向依赖，零循环依赖）。"""

from __future__ import annotations

from datetime import date
from decimal import Decimal
from typing import Any

from sqlalchemy.orm import Session

from app.core.primitives import ConflictError, ValidationError
from app.modules.assets import assert_fa_tx_reversible, record_fa_subledger_entry, resolve_fa_gl_account_id
from app.modules.bank import assert_bank_tx_reversible, get_bank_account_by_code, record_subledger_entry, resolve_bank_gl_account_id
from app.modules.gl import PostingLineInput, get_account, mark_transaction_reversed, post_entries
from app.modules.journals.models import (
    CompositeJournalHeader,
    CompositeJournalLine,
    JournalAccountType,
    JournalStatus,
)
from app.modules.journals.schemas import (
    CompositeJournalOut,
    CompositeJournalPostIn,
    CompositeJournalPostOut,
    CompositeJournalPreviewLineOut,
    CompositeJournalPreviewOut,
    CompositeJournalSubledgerPreviewOut,
    CompositeJournalVatPreviewOut,
    CompositeJournalReverseIn,
)
from app.modules.payables import (
    VendorDocType,
    apply_vendor_entry_to_doc,
    assert_vendor_tx_reversible,
    get_vendor_dto,
    record_vendor_ledger_entry,
    resolve_vendor_payables_account_id,
)
from app.modules.receivables import (
    CustomerDocType,
    apply_customer_entry_to_doc,
    assert_customer_tx_reversible,
    get_customer_dto,
    record_customer_ledger_entry,
    resolve_customer_accounts,
)
from app.modules.tax import (
    AllocationDirection,
    commit_trade_vat_entries,
    prepare_trade_vat_to_buffer,
)


def _infer_vendor_doc_type(raw: str | None, signed_amount: Decimal) -> VendorDocType:
    if raw:
        return VendorDocType(raw.strip().lower())
    # AP 习惯：负值 = 贷方应付发票；正值 = 借方付款/贷项通知单
    return VendorDocType.INVOICE if signed_amount < 0 else VendorDocType.PAYMENT


def _infer_customer_doc_type(raw: str | None, signed_amount: Decimal) -> CustomerDocType:
    if raw:
        return CustomerDocType(raw.strip().lower())
    # AR 习惯：正值 = 借方应收发票；负值 = 贷方收款/贷项通知单
    return CustomerDocType.INVOICE if signed_amount > 0 else CustomerDocType.RECEIPT


def _build_posting_plan(
    db: Session,
    hdr: CompositeJournalHeader,
    *,
    posting_date: date,
) -> tuple[
    list[PostingLineInput],
    list[tuple[int, CompositeJournalLine, int]],  # (gl_line_index, line, resolved_bank_id_or_0)
    list[dict[str, Any]],
]:
    """将跨子账凭证头与明细行展开为总账分录计划、子账落地任务与待提交 VAT 台账。"""
    if hdr.status != JournalStatus.DRAFT.value:
        raise ConflictError(f"跨子账凭证 {hdr.voucher_no} 当前状态为 {hdr.status}，仅草稿状态允许过账")
    if not hdr.lines or len(hdr.lines) < 2:
        raise ValidationError(f"跨子账凭证 {hdr.voucher_no} 至少需要 2 条明细行")

    gl_lines: list[PostingLineInput] = []
    subledger_tasks: list[tuple[int, CompositeJournalLine, int]] = []
    pending_vat_rows: list[dict[str, Any]] = []
    next_gl_ln = 1

    for ln in hdr.lines:
        amt = Decimal(ln.amount)
        desc = ln.description.strip() or hdr.description or f"Composite Journal {hdr.voucher_no}"
        atype = ln.account_type

        if atype == JournalAccountType.GL_ACCOUNT.value:
            if ln.gl_account_id is None:
                raise ValidationError(f"行 #{ln.line_no} 为总账科目行，必须指定 gl_account_id")
            get_account(db, ln.gl_account_id)

            if ln.vat_bus_group_code and ln.vat_prod_group_code:
                direction = (
                    AllocationDirection.SALES
                    if (ln.vat_direction or "").lower() == "sales"
                    else AllocationDirection.PURCHASE
                )
                # Purchase VAT: positive expense (debit) -> sign +1; Sales VAT: negative revenue (credit) -> sign +1
                if direction == AllocationDirection.PURCHASE:
                    sign_int = 1 if amt > 0 else -1
                else:
                    sign_int = 1 if amt < 0 else -1

                vat_res = prepare_trade_vat_to_buffer(
                    db,
                    direction=direction,
                    posting_date=posting_date,
                    document_type="general_journal",
                    document_no=hdr.voucher_no,
                    bus_group_code=ln.vat_bus_group_code,
                    prod_group_code=ln.vat_prod_group_code,
                    amount=abs(amt),
                    quantity=Decimal("1"),
                    prices_include_vat=ln.prices_include_vat,
                    sign_multiplier=sign_int,
                    counterparty_type="gl",
                    counterparty_no=hdr.voucher_no,
                    counterparty_name=hdr.description or hdr.voucher_no,
                    counterparty_tin="",
                    description=desc,
                    dimension_set_id=ln.dimension_set_id,
                    source_code="CJNL",
                )
                net_signed = vat_res.net_amount_lcy if amt > 0 else -vat_res.net_amount_lcy
                # Non-deductible VAT is capitalized back into the base expense/gl account
                if vat_res.non_deductible_amount_lcy > 0:
                    nd_signed = (
                        vat_res.non_deductible_amount_lcy if amt > 0 else -vat_res.non_deductible_amount_lcy
                    )
                    net_signed += nd_signed

                gl_lines.append(
                    PostingLineInput(
                        line_no=next_gl_ln,
                        account_id=ln.gl_account_id,
                        posting_date=posting_date,
                        document_date=hdr.document_date,
                        document_no=hdr.voucher_no,
                        external_document_no=hdr.external_document_no,
                        amount=net_signed,
                        description=desc,
                        document_type="general_journal",
                        dimension_set_id=ln.dimension_set_id,
                        source_code="CJNL",
                    )
                )
                next_gl_ln += 1

                for vgl in vat_res.gl_lines:
                    gl_lines.append(
                        PostingLineInput(
                            line_no=next_gl_ln,
                            account_id=vgl.account_id,
                            posting_date=posting_date,
                            document_date=hdr.document_date,
                            document_no=hdr.voucher_no,
                            external_document_no=hdr.external_document_no,
                            amount=Decimal(vgl.amount),
                            description=vgl.description or f"VAT {hdr.voucher_no}",
                            document_type="general_journal",
                            dimension_set_id=ln.dimension_set_id,
                            source_code="CJNL",
                            system_created=True,
                        )
                    )
                    next_gl_ln += 1
                pending_vat_rows.extend(vat_res.pending_vat_rows)
            else:
                gl_lines.append(
                    PostingLineInput(
                        line_no=next_gl_ln,
                        account_id=ln.gl_account_id,
                        posting_date=posting_date,
                        document_date=hdr.document_date,
                        document_no=hdr.voucher_no,
                        external_document_no=hdr.external_document_no,
                        amount=amt,
                        source_currency_code=ln.source_currency_code,
                        source_amount=ln.source_amount,
                        description=desc,
                        document_type="general_journal",
                        dimension_set_id=ln.dimension_set_id,
                        source_code="CJNL",
                    )
                )
                next_gl_ln += 1

        elif atype == JournalAccountType.VENDOR.value:
            if not ln.subledger_code:
                raise ValidationError(f"行 #{ln.line_no} 为供应商行，必须指定 subledger_code")
            v = get_vendor_dto(db, ln.subledger_code)
            if v.blocked:
                raise ConflictError(f"供应商 {v.code} 已停用/锁定，禁止过账")
            ap_acct_id = resolve_vendor_payables_account_id(db, v.code)
            gl_idx = len(gl_lines)
            gl_lines.append(
                PostingLineInput(
                    line_no=next_gl_ln,
                    account_id=ap_acct_id,
                    posting_date=posting_date,
                    document_date=hdr.document_date,
                    document_no=hdr.voucher_no,
                    external_document_no=hdr.external_document_no,
                    amount=amt,
                    source_currency_code=ln.source_currency_code,
                    source_amount=ln.source_amount,
                    description=desc,
                    document_type="vendor_journal",
                    dimension_set_id=ln.dimension_set_id,
                    source_code="CJNL",
                    system_created=True,
                )
            )
            subledger_tasks.append((gl_idx, ln, 0))
            next_gl_ln += 1

        elif atype == JournalAccountType.CUSTOMER.value:
            if not ln.subledger_code:
                raise ValidationError(f"行 #{ln.line_no} 为客户行，必须指定 subledger_code")
            c = get_customer_dto(db, ln.subledger_code)
            if c.blocked:
                raise ConflictError(f"客户 {c.code} 已停用/锁定，禁止过账")
            ar_acct_id, _rev = resolve_customer_accounts(db, c.code)
            gl_idx = len(gl_lines)
            gl_lines.append(
                PostingLineInput(
                    line_no=next_gl_ln,
                    account_id=ar_acct_id,
                    posting_date=posting_date,
                    document_date=hdr.document_date,
                    document_no=hdr.voucher_no,
                    external_document_no=hdr.external_document_no,
                    amount=amt,
                    source_currency_code=ln.source_currency_code,
                    source_amount=ln.source_amount,
                    description=desc,
                    document_type="customer_journal",
                    dimension_set_id=ln.dimension_set_id,
                    source_code="CJNL",
                    system_created=True,
                )
            )
            subledger_tasks.append((gl_idx, ln, 0))
            next_gl_ln += 1

        elif atype == JournalAccountType.BANK_ACCOUNT.value:
            if not ln.subledger_code:
                raise ValidationError(f"行 #{ln.line_no} 为银行账户行，必须指定 subledger_code")
            bref = get_bank_account_by_code(db, ln.subledger_code)
            if bref.currency_code is not None:
                src_ccy = (ln.source_currency_code or "").strip().upper()
                if src_ccy != bref.currency_code.upper() or ln.source_amount is None:
                    raise ValidationError(
                        f"行 #{ln.line_no} 银行账户 {bref.code} 的币种为 {bref.currency_code}，"
                        f"必须填写原币种 {bref.currency_code} 及原币金额"
                    )
            bank_gl_id = resolve_bank_gl_account_id(db, bref.id)
            gl_idx = len(gl_lines)
            gl_lines.append(
                PostingLineInput(
                    line_no=next_gl_ln,
                    account_id=bank_gl_id,
                    posting_date=posting_date,
                    document_date=hdr.document_date,
                    document_no=hdr.voucher_no,
                    external_document_no=hdr.external_document_no,
                    amount=amt,
                    source_currency_code=ln.source_currency_code,
                    source_amount=ln.source_amount,
                    description=desc,
                    document_type="bank_journal",
                    dimension_set_id=ln.dimension_set_id,
                    source_code="CJNL",
                    system_created=True,
                )
            )
            subledger_tasks.append((gl_idx, ln, bref.id))
            next_gl_ln += 1
        elif atype == JournalAccountType.FIXED_ASSET.value:
            if not ln.subledger_code:
                raise ValidationError(f"行 #{ln.line_no} 为固定资产行，必须指定 subledger_code（资产编码）")
            fa_ptype = (ln.subledger_doc_type or "acquisition").strip().lower()
            fa_gl_id, _fa_code, _book_code = resolve_fa_gl_account_id(
                db,
                ln.subledger_code,
                depreciation_book_code=ln.depreciation_book_code,
                fa_posting_type=fa_ptype,
            )
            gl_idx = len(gl_lines)
            gl_lines.append(
                PostingLineInput(
                    line_no=next_gl_ln,
                    account_id=fa_gl_id,
                    posting_date=posting_date,
                    document_date=hdr.document_date,
                    document_no=hdr.voucher_no,
                    external_document_no=hdr.external_document_no,
                    amount=amt,
                    source_currency_code=ln.source_currency_code,
                    source_amount=ln.source_amount,
                    description=desc,
                    document_type=f"fa_{fa_ptype}",
                    dimension_set_id=ln.dimension_set_id,
                    source_code="CJNL",
                    system_created=True,
                )
            )
            subledger_tasks.append((gl_idx, ln, 0))
            next_gl_ln += 1
        else:
            raise ValidationError(f"不支持的明细行类型: {atype}")

    total_net = sum((Decimal(g.amount) for g in gl_lines), Decimal("0"))
    if total_net != 0:
        raise ValidationError(f"跨子账凭证 {hdr.voucher_no} 借贷不平衡，差额为 {total_net}")

    return gl_lines, subledger_tasks, pending_vat_rows


def execute_composite_journal_posting(
    db: Session,
    hdr: CompositeJournalHeader,
    payload: CompositeJournalPostIn,
    *,
    user_id: str,
    _allow_auto_reverse: bool = True,
) -> CompositeJournalPostOut:
    pdate = payload.posting_date or hdr.posting_date
    gl_lines, subledger_tasks, pending_vat_rows = _build_posting_plan(db, hdr, posting_date=pdate)

    tx_no_raw, _reg, posted_gl_entries = post_entries(db, gl_lines, user_id=user_id)
    tx_no = int(tx_no_raw)

    vat_entry_nos: list[int] = []
    if pending_vat_rows:
        vat_entry_nos = commit_trade_vat_entries(
            db,
            pending_vat_rows=pending_vat_rows,
            gl_transaction_no=tx_no,
        )

    vendor_entry_nos: list[int] = []
    customer_entry_nos: list[int] = []
    bank_entry_nos: list[int] = []
    fa_entry_nos: list[int] = []
    applied_entries: list[dict[str, str | int]] = []

    for gl_idx, ln, bank_id in subledger_tasks:
        amt = Decimal(ln.amount)
        desc = ln.description.strip() or hdr.description or f"Composite Journal {hdr.voucher_no}"

        if ln.account_type == JournalAccountType.VENDOR.value:
            assert ln.subledger_code is not None
            v_doc_type = _infer_vendor_doc_type(ln.subledger_doc_type, amt)
            vle = record_vendor_ledger_entry(
                db,
                vendor_code=ln.subledger_code,
                posting_date=pdate,
                due_date=ln.due_date,
                document_type=v_doc_type,
                document_no=hdr.voucher_no,
                external_document_no=hdr.external_document_no,
                signed_amount_lcy=amt,
                gl_transaction_no=tx_no,
                description=desc,
                user_id=user_id,
            )
            vendor_entry_nos.append(vle.entry_no)
            if ln.applies_to_doc_no:
                tgt_eno, app_amt = apply_vendor_entry_to_doc(
                    db,
                    source_entry_no=vle.entry_no,
                    target_document_no=ln.applies_to_doc_no,
                    posting_date=pdate,
                )
                applied_entries.append(
                    {
                        "subledger": "vendor",
                        "source_entry_no": vle.entry_no,
                        "target_entry_no": tgt_eno,
                        "applied_amount_lcy": str(app_amt),
                    }
                )

        elif ln.account_type == JournalAccountType.CUSTOMER.value:
            assert ln.subledger_code is not None
            c_doc_type = _infer_customer_doc_type(ln.subledger_doc_type, amt)
            cle = record_customer_ledger_entry(
                db,
                customer_code=ln.subledger_code,
                posting_date=pdate,
                due_date=ln.due_date,
                document_type=c_doc_type,
                document_no=hdr.voucher_no,
                external_document_no=hdr.external_document_no,
                signed_amount_lcy=amt,
                gl_transaction_no=tx_no,
                description=desc,
                user_id=user_id,
            )
            customer_entry_nos.append(cle.entry_no)
            if ln.applies_to_doc_no:
                tgt_eno, app_amt = apply_customer_entry_to_doc(
                    db,
                    source_entry_no=cle.entry_no,
                    target_document_no=ln.applies_to_doc_no,
                    posting_date=pdate,
                )
                applied_entries.append(
                    {
                        "subledger": "customer",
                        "source_entry_no": cle.entry_no,
                        "target_entry_no": tgt_eno,
                        "applied_amount_lcy": str(app_amt),
                    }
                )

        elif ln.account_type == JournalAccountType.BANK_ACCOUNT.value:
            gl_entry = posted_gl_entries[gl_idx]
            assert ln.subledger_code is not None
            bref = get_bank_account_by_code(db, ln.subledger_code)
            bank_amt = Decimal(ln.source_amount) if (bref.currency_code is not None and ln.source_amount is not None) else amt
            ble = record_subledger_entry(
                db,
                bank_account_id=bank_id,
                posting_date=pdate,
                document_type="bank_journal",
                document_no=hdr.voucher_no,
                description=desc,
                amount=bank_amt,
                amount_lcy=amt,
                gl_transaction_no=tx_no,
                gl_entry_no=gl_entry.entry_no,
            )
            bank_entry_nos.append(ble.entry_no)

        elif ln.account_type == JournalAccountType.FIXED_ASSET.value:
            assert ln.subledger_code is not None
            fa_ptype = (ln.subledger_doc_type or "acquisition").strip().lower()
            fale = record_fa_subledger_entry(
                db,
                fa_code=ln.subledger_code,
                depreciation_book_code=ln.depreciation_book_code,
                posting_date=pdate,
                fa_posting_type=fa_ptype,
                document_no=hdr.voucher_no,
                signed_amount_lcy=amt,
                gl_transaction_no=tx_no,
                dimension_set_id=ln.dimension_set_id,
                description=desc,
                user_id=user_id,
            )
            fa_entry_nos.append(fale.entry_no)

    hdr.posting_date = pdate
    hdr.status = JournalStatus.POSTED.value
    hdr.gl_transaction_no = tx_no
    db.flush()

    rev_vno: str | None = None
    rev_tx_no: int | None = None
    if _allow_auto_reverse and hdr.auto_reverse_date is not None:
        if hdr.auto_reverse_date <= pdate:
            raise ValidationError("自动冲回日期 auto_reverse_date 必须晚于过账日期")
        rev_vno = f"{hdr.voucher_no}-REV"
        rev_hdr = CompositeJournalHeader(
            voucher_no=rev_vno,
            batch_code=hdr.batch_code,
            posting_date=hdr.auto_reverse_date,
            document_date=hdr.auto_reverse_date,
            external_document_no=hdr.external_document_no,
            description=f"Auto-Reversal of {hdr.voucher_no}",
            reversed_from_voucher_no=hdr.voucher_no,
            status=JournalStatus.DRAFT.value,
            created_by=user_id,
        )
        for ln in hdr.lines:
            rev_hdr.lines.append(
                CompositeJournalLine(
                    line_no=ln.line_no,
                    account_type=ln.account_type,
                    gl_account_id=ln.gl_account_id,
                    subledger_code=ln.subledger_code,
                    subledger_doc_type=ln.subledger_doc_type,
                depreciation_book_code=ln.depreciation_book_code,
                    due_date=hdr.auto_reverse_date if ln.due_date else None,
                    applies_to_doc_no=None,
                    description=f"Reversal: {ln.description}" if ln.description else f"Reversal of {hdr.voucher_no}",
                    amount=-Decimal(ln.amount),
                    source_currency_code=ln.source_currency_code,
                    source_amount=(-Decimal(ln.source_amount) if ln.source_amount is not None else None),
                    vat_bus_group_code=ln.vat_bus_group_code,
                    vat_prod_group_code=ln.vat_prod_group_code,
                    vat_direction=ln.vat_direction,
                    prices_include_vat=ln.prices_include_vat,
                    dimension_set_id=ln.dimension_set_id,
                )
            )
        db.add(rev_hdr)
        hdr.reversal_voucher_no = rev_vno
        db.flush()

        if hdr.auto_post_reversal:
            rev_out = execute_composite_journal_posting(
                db,
                rev_hdr,
                CompositeJournalPostIn(posting_date=hdr.auto_reverse_date),
                user_id=user_id,
                _allow_auto_reverse=False,
            )
            rev_tx_no = rev_out.gl_transaction_no

    db.refresh(hdr)
    return CompositeJournalPostOut(
        voucher=CompositeJournalOut.model_validate(hdr),
        voucher_no=hdr.voucher_no,
        gl_transaction_no=tx_no,
        vendor_ledger_entry_nos=vendor_entry_nos,
        customer_ledger_entry_nos=customer_entry_nos,
        bank_ledger_entry_nos=bank_entry_nos,
        fa_ledger_entry_nos=fa_entry_nos,
        vat_entry_nos=vat_entry_nos,
        applied_entries=applied_entries,
        reversal_voucher_no=rev_vno,
        reversal_gl_transaction_no=rev_tx_no,
    )


def preview_composite_journal_posting(
    db: Session,
    hdr: CompositeJournalHeader,
    payload: CompositeJournalPostIn,
) -> CompositeJournalPreviewOut:
    """沙箱预览过账：展开总账、税务与子账分录并返回精确借贷平衡校验结果（不落库）。"""
    pdate = payload.posting_date or hdr.posting_date
    gl_lines, subledger_tasks, pending_vat_rows = _build_posting_plan(db, hdr, posting_date=pdate)

    total_debit = sum((Decimal(g.amount) for g in gl_lines if Decimal(g.amount) > 0), Decimal("0"))
    total_credit = sum((-Decimal(g.amount) for g in gl_lines if Decimal(g.amount) < 0), Decimal("0"))

    v_cnt = sum(1 for _, ln, _ in subledger_tasks if ln.account_type == JournalAccountType.VENDOR.value)
    c_cnt = sum(1 for _, ln, _ in subledger_tasks if ln.account_type == JournalAccountType.CUSTOMER.value)
    b_cnt = sum(1 for _, ln, _ in subledger_tasks if ln.account_type == JournalAccountType.BANK_ACCOUNT.value)
    fa_cnt = sum(1 for _, ln, _ in subledger_tasks if ln.account_type == JournalAccountType.FIXED_ASSET.value)

    sub_preview: list[CompositeJournalSubledgerPreviewOut] = []
    for gl_idx, ln, _bank_id in subledger_tasks:
        amt = Decimal(ln.amount)
        desc = ln.description.strip() or hdr.description or f"Composite Journal {hdr.voucher_no}"
        mapped_acc_id = gl_lines[gl_idx].account_id
        code = ln.subledger_code or ""
        if ln.account_type == JournalAccountType.BANK_ACCOUNT.value:
            bref = get_bank_account_by_code(db, code)
            sub_preview.append(
                CompositeJournalSubledgerPreviewOut(
                    subledger="bank",
                    code=bref.code,
                    name=bref.name,
                    doc_type="bank_entry",
                    amount_lcy=amt,
                    currency_code=ln.source_currency_code or bref.currency_code,
                    source_amount=Decimal(ln.source_amount) if ln.source_amount is not None else None,
                    mapped_gl_account_id=mapped_acc_id,
                    description=desc,
                )
            )
        elif ln.account_type == JournalAccountType.CUSTOMER.value:
            c = get_customer_dto(db, code)
            ctype = _infer_customer_doc_type(ln.subledger_doc_type, amt).value
            sub_preview.append(
                CompositeJournalSubledgerPreviewOut(
                    subledger="customer",
                    code=c.code,
                    name=c.name,
                    doc_type=ctype,
                    applies_to_doc_no=ln.applies_to_doc_no,
                    amount_lcy=amt,
                    currency_code=ln.source_currency_code,
                    source_amount=Decimal(ln.source_amount) if ln.source_amount is not None else None,
                    mapped_gl_account_id=mapped_acc_id,
                    description=desc,
                )
            )
        elif ln.account_type == JournalAccountType.VENDOR.value:
            v = get_vendor_dto(db, code)
            vtype = _infer_vendor_doc_type(ln.subledger_doc_type, amt).value
            sub_preview.append(
                CompositeJournalSubledgerPreviewOut(
                    subledger="vendor",
                    code=v.code,
                    name=v.name,
                    doc_type=vtype,
                    applies_to_doc_no=ln.applies_to_doc_no,
                    amount_lcy=amt,
                    currency_code=ln.source_currency_code,
                    source_amount=Decimal(ln.source_amount) if ln.source_amount is not None else None,
                    mapped_gl_account_id=mapped_acc_id,
                    description=desc,
                )
            )
        elif ln.account_type == JournalAccountType.FIXED_ASSET.value:
            sub_preview.append(
                CompositeJournalSubledgerPreviewOut(
                    subledger="fa",
                    code=code,
                    name=code,
                    doc_type=(ln.subledger_doc_type or "acquisition"),
                    amount_lcy=amt,
                    mapped_gl_account_id=mapped_acc_id,
                    description=desc,
                )
            )

    vat_preview: list[CompositeJournalVatPreviewOut] = [
        CompositeJournalVatPreviewOut(
            tax_type_code=str(vr.get("tax_type_code", "")),
            direction=str(vr.get("direction", "input")),
            rate_pct=Decimal(vr.get("rate_pct", 0)),
            bus_group_code=vr.get("bus_group_code"),
            prod_group_code=vr.get("prod_group_code"),
            base_amount=Decimal(vr.get("base_amount", 0)),
            vat_amount=Decimal(vr.get("vat_amount", 0)),
            non_deductible_amount=Decimal(vr.get("non_deductible_amount", 0)),
            mapped_gl_account_id=vr.get("gl_account_id"),
            description=str(vr.get("description", "")),
        )
        for vr in pending_vat_rows
    ]

    return CompositeJournalPreviewOut(
        voucher_no=hdr.voucher_no,
        gl_lines=[
            CompositeJournalPreviewLineOut(
                account_id=g.account_id,
                amount=Decimal(g.amount),
                description=g.description,
                source_code=g.source_code or "CJNL",
                system_created=bool(g.system_created),
            )
            for g in gl_lines
        ],
        total_debit_lcy=total_debit,
        total_credit_lcy=total_credit,
        balanced=(total_debit == total_credit),
        vendor_entry_count=v_cnt,
        customer_entry_count=c_cnt,
        bank_entry_count=b_cnt,
        fa_entry_count=fa_cnt,
        vat_entry_count=len(pending_vat_rows),
        subledger_lines=sub_preview,
        vat_lines=vat_preview,
    )


def reverse_composite_journal_voucher(
    db: Session,
    hdr: CompositeJournalHeader,
    payload: CompositeJournalReverseIn,
    *,
    user_id: str,
) -> CompositeJournalPostOut:
    """已过账跨子账凭证事后一键红字冲销（同步冲销总账、AP/AR、银行与税务台账）。"""
    if hdr.status != JournalStatus.POSTED.value:
        raise ConflictError(f"跨子账凭证 {hdr.voucher_no} 状态为 {hdr.status}，仅已过账凭证允许红字冲销")
    if hdr.reversed_from_voucher_no:
        raise ConflictError(f"跨子账凭证 {hdr.voucher_no} 本身是冲销凭证（源自 {hdr.reversed_from_voucher_no}），禁止二次冲销")
    if hdr.reversal_voucher_no:
        raise ConflictError(f"跨子账凭证 {hdr.voucher_no} 已被冲销（冲销凭证 {hdr.reversal_voucher_no}）")

    # 各自子账执行自己的冲销前置守卫（编排层不硬编码子账业务规则）
    if hdr.gl_transaction_no is not None:
        acct_types = {ln.account_type for ln in hdr.lines}
        if JournalAccountType.BANK_ACCOUNT.value in acct_types:
            assert_bank_tx_reversible(db, hdr.gl_transaction_no)
        if JournalAccountType.FIXED_ASSET.value in acct_types:
            assert_fa_tx_reversible(db, hdr.gl_transaction_no)
        if JournalAccountType.VENDOR.value in acct_types:
            assert_vendor_tx_reversible(db, hdr.gl_transaction_no)
        if JournalAccountType.CUSTOMER.value in acct_types:
            assert_customer_tx_reversible(db, hdr.gl_transaction_no)

    rev_date = payload.posting_date or hdr.posting_date
    rev_vno = f"{hdr.voucher_no}-REV"
    reason_suffix = f" ({payload.reason.strip()})" if payload.reason.strip() else ""

    rev_hdr = CompositeJournalHeader(
        voucher_no=rev_vno,
        batch_code=hdr.batch_code,
        posting_date=rev_date,
        document_date=rev_date,
        external_document_no=hdr.external_document_no,
        description=f"Reversal of {hdr.voucher_no}{reason_suffix}"[:240],
        reversed_from_voucher_no=hdr.voucher_no,
        status=JournalStatus.DRAFT.value,
        created_by=user_id,
    )
    for ln in hdr.lines:
        rev_hdr.lines.append(
            CompositeJournalLine(
                line_no=ln.line_no,
                account_type=ln.account_type,
                gl_account_id=ln.gl_account_id,
                subledger_code=ln.subledger_code,
                subledger_doc_type=ln.subledger_doc_type,
                depreciation_book_code=ln.depreciation_book_code,
                due_date=rev_date if ln.due_date else None,
                applies_to_doc_no=None,
                description=f"Reversal: {ln.description}" if ln.description else f"Reversal of {hdr.voucher_no}",
                amount=-Decimal(ln.amount),
                source_currency_code=ln.source_currency_code,
                source_amount=(-Decimal(ln.source_amount) if ln.source_amount is not None else None),
                vat_bus_group_code=ln.vat_bus_group_code,
                vat_prod_group_code=ln.vat_prod_group_code,
                vat_direction=ln.vat_direction,
                prices_include_vat=ln.prices_include_vat,
                dimension_set_id=ln.dimension_set_id,
            )
        )
    db.add(rev_hdr)
    db.flush()

    rev_out = execute_composite_journal_posting(
        db,
        rev_hdr,
        CompositeJournalPostIn(posting_date=rev_date),
        user_id=user_id,
        _allow_auto_reverse=False,
    )
    if hdr.gl_transaction_no is not None:
        mark_transaction_reversed(
            db,
            original_tx_no=hdr.gl_transaction_no,
            reversal_tx_no=rev_out.gl_transaction_no,
        )
    hdr.status = JournalStatus.REVERSED.value
    hdr.reversal_voucher_no = rev_vno
    db.flush()
    return rev_out
