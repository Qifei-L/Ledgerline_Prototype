from __future__ import annotations

import base64
from collections.abc import Iterable, Iterator
import csv
from datetime import date
import io
from typing import Any, Generic, TypeVar

from fastapi.responses import StreamingResponse
from openpyxl import Workbook
from pydantic import BaseModel, Field

from app.core.primitives import ValidationError

T = TypeVar("T")

DEFAULT_PAGE_SIZE = 50
MAX_PAGE_SIZE = 200
MAX_PDF_ROWS = 5000


class PageInfo(BaseModel):
    page: int = Field(ge=1)
    page_size: int = Field(ge=1, le=MAX_PAGE_SIZE)
    total: int = Field(ge=0)
    has_more: bool
    next_cursor: str | None = None


class PagedReportOut(BaseModel, Generic[T]):
    """所有只读报表的统一分页信封：items 为当前页，summary 永远为全量口径汇总。"""

    items: list[T]
    summary: dict[str, Any] = Field(default_factory=dict)
    page_info: PageInfo


def normalize_page_params(page: int, page_size: int) -> tuple[int, int]:
    if page < 1:
        raise ValidationError("页码 page 必须 >= 1")
    if page_size < 1 or page_size > MAX_PAGE_SIZE:
        raise ValidationError(f"每页条数 page_size 必须在 1 到 {MAX_PAGE_SIZE} 之间")
    return page, page_size


def encode_ledger_cursor(posting_date: date, entry_no: int) -> str:
    raw = f"{posting_date.isoformat()}|{entry_no}".encode("utf-8")
    return base64.urlsafe_b64encode(raw).decode("ascii")


def decode_ledger_cursor(cursor: str | None) -> tuple[date | None, int | None]:
    if not cursor:
        return None, None
    try:
        decoded = base64.urlsafe_b64decode(cursor.encode("ascii")).decode("utf-8")
        d_str, e_str = decoded.split("|", 1)
        return date.fromisoformat(d_str), int(e_str)
    except Exception as exc:
        raise ValidationError(f"无效的分页游标 cursor: {cursor}") from exc


def paginate_in_memory(
    rows: list[T], *, page: int, page_size: int
) -> tuple[list[T], PageInfo]:
    """对已完成 SQL GROUP BY 的紧凑结果集（如科目余额/报表行）做统一分页切片。"""
    p, ps = normalize_page_params(page, page_size)
    total = len(rows)
    start = (p - 1) * ps
    end = start + ps
    sliced = rows[start:end]
    return sliced, PageInfo(
        page=p,
        page_size=ps,
        total=total,
        has_more=end < total,
        next_cursor=None,
    )


def assert_pdf_row_limit(row_count: int, *, max_rows: int = MAX_PDF_ROWS) -> None:
    if row_count > max_rows:
        raise ValidationError(
            f"当前报表共 {row_count} 行，超过 PDF/HTML 单次打印安全上限（{max_rows} 行）。"
            f"请缩小日期范围，或改用 format=csv / format=xlsx 流式导出。"
        )


def stream_csv_response(
    *,
    headers: list[str],
    row_iter: Iterable[list[Any]],
    filename: str,
) -> StreamingResponse:
    """UTF-8 BOM 流式 CSV 导出（恒定内存，Excel 双击不乱码）。"""

    def _gen() -> Iterator[bytes]:
        buf = io.StringIO()
        writer = csv.writer(buf)
        buf.write("\ufeff")
        writer.writerow(headers)
        yield buf.getvalue().encode("utf-8")
        buf.seek(0)
        buf.truncate(0)

        batch_count = 0
        for row in row_iter:
            writer.writerow(["" if v is None else str(v) for v in row])
            batch_count += 1
            if batch_count >= 500:
                yield buf.getvalue().encode("utf-8")
                buf.seek(0)
                buf.truncate(0)
                batch_count = 0
        if buf.tell() > 0:
            yield buf.getvalue().encode("utf-8")

    return StreamingResponse(
        _gen(),
        media_type="text/csv; charset=utf-8",
        headers={"Content-Disposition": f'attachment; filename="{filename}"'},
    )


def build_streaming_xlsx_bytes(
    *,
    sheet_name: str,
    title: str,
    headers: list[str],
    row_iter: Iterable[list[Any]],
) -> bytes:
    """使用 openpyxl write_only=True 低内存流式构建大表 Excel 工作簿。"""
    wb = Workbook(write_only=True)
    ws = wb.create_sheet(title=sheet_name[:31])
    ws.append([title])
    ws.append(headers)
    for row in row_iter:
        ws.append(["" if v is None else v for v in row])
    out = io.BytesIO()
    wb.save(out)
    return out.getvalue()
