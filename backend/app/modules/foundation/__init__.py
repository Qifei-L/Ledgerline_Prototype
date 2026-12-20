"""基础横切模块公开契约（No. Series、Company、Audit Codes、Change Log、Templates、Units of Measure）。"""

from app.modules.foundation.audit import (
    record_change,
    register_change_log_listeners,
    seed_default_audit_codes,
    validate_reason_code,
    validate_source_code,
)
from app.modules.foundation.company import get_company_info
from app.modules.foundation.schemas import UomConvertOut, UomOut
from app.modules.foundation.service import (
    allocate_next_no,
    is_reuse_on_reversal_allowed,
    preview_next_no,
    validate_manual_no,
)
from app.modules.foundation.templates import (
    DocTemplateContract,
    register_doc_contract,
    render_document,
)
from app.modules.foundation.uom import (
    convert_uom_qty,
    register_uom_delete_guard,
    seed_default_uoms,
    validate_uom_code,
)

__all__ = [
    "DocTemplateContract",
    "UomConvertOut",
    "UomOut",
    "allocate_next_no",
    "convert_uom_qty",
    "get_company_info",
    "is_reuse_on_reversal_allowed",
    "preview_next_no",
    "record_change",
    "register_change_log_listeners",
    "register_doc_contract",
    "register_uom_delete_guard",
    "render_document",
    "seed_default_audit_codes",
    "seed_default_uoms",
    "validate_manual_no",
    "validate_reason_code",
    "validate_source_code",
    "validate_uom_code",
]
