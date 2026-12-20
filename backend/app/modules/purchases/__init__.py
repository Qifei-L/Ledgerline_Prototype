"""采购模块公开契约（零 ORM 泄漏）。"""

from __future__ import annotations

from app.modules.purchases.models import PurchaseDocStatus, PurchaseDocType, PurchaseLineType
from app.modules.purchases.schemas import (
    PostedPurchaseCrMemoOut,
    PostedPurchaseInvoiceOut,
    PostedPurchaseReceiptOut,
    PurchaseDocumentCreate,
    PurchaseDocumentOut,
    PurchasePostIn,
    PurchasePostOut,
    PurchasePreviewOut,
    UndoReceiptIn,
    UndoReceiptOut,
)
from app.modules.purchases.service import (
    create_purchase_document,
    post_purchase_document,
    preview_purchase_posting,
    undo_receipt,
)

__all__ = [
    "PostedPurchaseCrMemoOut",
    "PostedPurchaseInvoiceOut",
    "PostedPurchaseReceiptOut",
    "PurchaseDocStatus",
    "PurchaseDocType",
    "PurchaseDocumentCreate",
    "PurchaseDocumentOut",
    "PurchaseLineType",
    "PurchasePostIn",
    "PurchasePostOut",
    "PurchasePreviewOut",
    "UndoReceiptIn",
    "UndoReceiptOut",
    "create_purchase_document",
    "post_purchase_document",
    "preview_purchase_posting",
    "undo_receipt",
]
