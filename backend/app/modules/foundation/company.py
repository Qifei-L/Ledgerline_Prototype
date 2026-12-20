from __future__ import annotations

from sqlalchemy.orm import Session

from app.modules.foundation.audit import record_change
from app.modules.foundation.models import CompanyInfo
from app.modules.foundation.schemas import CompanyInfoUpsert

_TRACKED_FIELDS = (
    "legal_name",
    "display_name",
    "tax_id",
    "registration_no",
    "address",
    "city",
    "country_code",
    "phone",
    "email",
    "website",
    "bank_name",
    "bank_account_no",
    "iban_or_swift",
    "fiscal_year_start_month",
    "logo_attachment_id",
)


def get_company_info(db: Session) -> CompanyInfo:
    """获取当前账套的公司主体资料（单行表 id=1，首次访问自动初始化空记录）。"""
    info = db.get(CompanyInfo, 1)
    if info is None:
        info = CompanyInfo(id=1)
        db.add(info)
        db.flush()
        db.refresh(info)
    return info


def upsert_company_info(db: Session, payload: CompanyInfoUpsert) -> CompanyInfo:
    info = get_company_info(db)
    actor = payload.actor.strip() or "system"
    new_values = {
        "legal_name": payload.legal_name.strip(),
        "display_name": payload.display_name.strip(),
        "tax_id": payload.tax_id.strip(),
        "registration_no": payload.registration_no.strip(),
        "address": payload.address.strip(),
        "city": payload.city.strip(),
        "country_code": payload.country_code.strip().upper(),
        "phone": payload.phone.strip(),
        "email": payload.email.strip(),
        "website": payload.website.strip(),
        "bank_name": payload.bank_name.strip(),
        "bank_account_no": payload.bank_account_no.strip(),
        "iban_or_swift": payload.iban_or_swift.strip().upper(),
        "fiscal_year_start_month": payload.fiscal_year_start_month,
        "logo_attachment_id": payload.logo_attachment_id,
    }

    for field in _TRACKED_FIELDS:
        old_val = getattr(info, field)
        new_val = new_values[field]
        if old_val != new_val:
            setattr(info, field, new_val)
            record_change(
                db,
                actor=actor,
                domain="foundation",
                entity_type="company_info",
                entity_id="1",
                action="update",
                field_name=field,
                old_value=None if old_val is None else str(old_val),
                new_value=None if new_val is None else str(new_val),
                summary=f"更新公司资料字段 {field}",
            )

    db.flush()
    db.refresh(info)
    return info
