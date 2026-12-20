"""销售模块公开契约（零 ORM 泄漏）。"""

from __future__ import annotations

from app.modules.sales.models import SalesDocStatus, SalesDocType, SalesLineType
from app.modules.sales.schemas import (
    PostedSalesCrMemoOut,
    PostedSalesInvoiceOut,
    PostedSalesShipmentOut,
    SalesDocumentCreate,
    SalesDocumentOut,
    SalesPostIn,
    SalesPostOut,
    SalesPreviewOut,
    UndoShipmentIn,
    UndoShipmentOut,
)
from app.modules.sales.service import (
    create_sales_document,
    post_sales_document,
    preview_sales_posting,
    undo_shipment,
)

__all__ = [
    "PostedSalesCrMemoOut",
    "PostedSalesInvoiceOut",
    "PostedSalesShipmentOut",
    "SalesDocStatus",
    "SalesDocType",
    "SalesDocumentCreate",
    "SalesDocumentOut",
    "SalesLineType",
    "SalesPostIn",
    "SalesPostOut",
    "SalesPreviewOut",
    "UndoShipmentIn",
    "UndoShipmentOut",
    "create_sales_document",
    "post_sales_document",
    "preview_sales_posting",
    "undo_shipment",
]
