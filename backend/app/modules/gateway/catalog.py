from __future__ import annotations

from dataclasses import dataclass, field
import re
from typing import Any

SCHEMA_DEPTH = 5

# 对齐 Rust apps/api/src/integrations/mcp/api/catalog.rs 的硬排除清单
EXCLUDED: tuple[tuple[str, str], ...] = (
    ("/api/v1/iam", "user, role, and API key administration"),
    ("/api/v1/gateway", "gateway meta endpoints"),
    ("/health", "health check endpoint"),
)

EXCLUDED_WRITES: tuple[tuple[str, str], ...] = (
    ("/api/v1/company", "company profile configuration"),
    ("/api/v1/gl/setup", "general ledger global setup"),
    ("/api/v1/gl/periods", "accounting period management"),
    ("/api/v1/gl/closing", "fiscal year income statement closing"),
)

# 允许通过 call_api_read 调用的无副作用预览 POST 接口
READ_POSTS: tuple[str, ...] = (
    "/api/v1/templates/preview-draft",
    "/api/v1/gl/vouchers/{voucher_id}/preview",
)

HIGH_RISK_WORDS: frozenset[str] = frozenset(
    {"post", "void", "reverse", "close", "settle", "delete", "archive", "restore"}
)
HIGH_RISK_PREFIXES: tuple[str, ...] = ("depreciat", "valuat", "revalu")

SYNONYMS: dict[str, tuple[str, ...]] = {
    "journal": ("voucher", "vouchers"),
    "entry": ("entries", "ledger", "voucher"),
    "account": ("accounts", "coa"),
    "coa": ("accounts",),
    "period": ("periods", "fiscal"),
    "fx": ("currency", "currencies", "revalue", "exchange"),
    "print": ("template", "templates", "export"),
    "excel": ("template", "templates", "export"),
    "pdf": ("template", "templates", "export"),
    "audit": ("change-log", "audit-codes"),
    "note": ("notes", "comment"),
    "file": ("attachments",),
}


def normalize_api_path(raw: str) -> str:
    path = raw.strip().split("?", 1)[0].rstrip("/")
    if not path:
        return "/"
    if not path.startswith("/"):
        path = "/" + path
    if not path.startswith("/api/v1") and path != "/health":
        path = "/api/v1" + path
    return path


def _under(path: str, prefix: str) -> bool:
    return path == prefix or path.startswith(prefix + "/")


def check_exclusion(method: str, path: str) -> str | None:
    norm = normalize_api_path(path)
    upper = method.strip().upper()
    for prefix, reason in EXCLUDED:
        if _under(norm, prefix):
            return reason
    if upper != "GET" and norm not in READ_POSTS and not norm.endswith("/preview"):
        for prefix, reason in EXCLUDED_WRITES:
            if _under(norm, prefix):
                return reason
    return None


def is_high_risk_operation(method: str, path: str) -> bool:
    if method.strip().upper() == "DELETE":
        return True
    tokens = [t for t in re.split(r"[^a-z0-9]+", path.lower()) if t]
    for tok in tokens:
        if tok in HIGH_RISK_WORDS or any(tok.startswith(p) for p in HIGH_RISK_PREFIXES):
            return True
    return False


def _deref_schema(schema: Any, root: dict[str, Any], depth: int = 0) -> Any:
    if depth >= SCHEMA_DEPTH:
        return schema
    if isinstance(schema, list):
        return [_deref_schema(item, root, depth + 1) for item in schema]
    if not isinstance(schema, dict):
        return schema
    if "$ref" in schema and isinstance(schema["$ref"], str):
        ref = schema["$ref"]
        if ref.startswith("#/"):
            target: Any = root
            for part in ref[2:].split("/"):
                if isinstance(target, dict) and part in target:
                    target = target[part]
                else:
                    return schema
            return _deref_schema(target, root, depth + 1)
    return {k: _deref_schema(v, root, depth + 1) for k, v in schema.items()}


@dataclass(frozen=True)
class ApiOperation:
    method: str
    path: str
    tag: str
    summary: str
    access: str  # "read" | "write"
    high_risk: bool
    path_params: tuple[str, ...]
    query_params: list[dict[str, Any]]
    body_schema: dict[str, Any] | None
    body_required: bool
    search_tokens: frozenset[str] = field(default_factory=frozenset)

    def to_summary_dict(self) -> dict[str, Any]:
        return {
            "method": self.method,
            "path": self.path,
            "tag": self.tag,
            "summary": self.summary,
            "access": self.access,
            "high_risk": self.high_risk,
        }

    def to_detail_dict(self) -> dict[str, Any]:
        out = self.to_summary_dict()
        out["path_params"] = list(self.path_params)
        out["query_params"] = self.query_params
        out["body_required"] = self.body_required
        if self.body_schema is not None:
            out["body_schema"] = self.body_schema
        return out


class ApiCatalog:
    """从 FastAPI 实时 OpenAPI 文档动态构建的接口目录，供 AI 对话框与 MCP 共用。"""

    def __init__(self, ops: list[ApiOperation]) -> None:
        self.ops = ops
        self._exact: dict[tuple[str, str], ApiOperation] = {
            (op.method, op.path): op for op in ops
        }

    @classmethod
    def from_openapi(cls, spec: dict[str, Any]) -> ApiCatalog:
        ops: list[ApiOperation] = []
        paths = spec.get("paths", {})
        for raw_path, methods in sorted(paths.items()):
            if not isinstance(methods, dict):
                continue
            for raw_method, detail in sorted(methods.items()):
                method = raw_method.upper()
                if method not in {"GET", "POST", "PUT", "PATCH", "DELETE"}:
                    continue
                if not isinstance(detail, dict):
                    continue
                if check_exclusion(method, raw_path) is not None:
                    continue

                access = "read" if (method == "GET" or raw_path in READ_POSTS or raw_path.endswith("/preview")) else "write"
                tags = detail.get("tags") or []
                tag = str(tags[0]) if tags else ""
                summary = str(detail.get("summary") or detail.get("operationId") or "").strip()

                path_params: list[str] = []
                query_params: list[dict[str, Any]] = []
                for param in detail.get("parameters") or []:
                    if not isinstance(param, dict):
                        continue
                    loc = param.get("in")
                    name = str(param.get("name", ""))
                    if loc == "path" and name:
                        path_params.append(name)
                    elif loc == "query" and name:
                        query_params.append(
                            {
                                "name": name,
                                "required": bool(param.get("required", False)),
                                "schema": _deref_schema(param.get("schema", {}), spec),
                            }
                        )

                body_schema: dict[str, Any] | None = None
                body_required = False
                req_body = detail.get("requestBody")
                if isinstance(req_body, dict):
                    body_required = bool(req_body.get("required", False))
                    content = req_body.get("content") or {}
                    json_content = content.get("application/json")
                    if isinstance(json_content, dict) and "schema" in json_content:
                        body_schema = _deref_schema(json_content["schema"], spec)

                token_source = f"{method} {raw_path} {tag} {summary}".lower()
                tokens = frozenset(t for t in re.split(r"[^a-z0-9\u4e00-\u9fff]+", token_source) if t)
                ops.append(
                    ApiOperation(
                        method=method,
                        path=raw_path,
                        tag=tag,
                        summary=summary,
                        access=access,
                        high_risk=(access == "write" and is_high_risk_operation(method, raw_path)),
                        path_params=tuple(path_params),
                        query_params=query_params,
                        body_schema=body_schema,
                        body_required=body_required,
                        search_tokens=tokens,
                    )
                )
        return cls(ops)

    def find(self, method: str, path: str) -> ApiOperation | None:
        return self._exact.get((method.strip().upper(), normalize_api_path(path)))

    def match_concrete(self, method: str, raw_path: str) -> tuple[ApiOperation, dict[str, str]] | None:
        upper = method.strip().upper()
        norm = normalize_api_path(raw_path)
        exact = self._exact.get((upper, norm))
        if exact is not None:
            return exact, {}

        segs = [s for s in norm.split("/") if s]
        for op in self.ops:
            if op.method != upper:
                continue
            op_segs = [s for s in op.path.split("/") if s]
            if len(op_segs) != len(segs):
                continue
            params: dict[str, str] = {}
            matched = True
            for op_seg, actual_seg in zip(op_segs, segs, strict=True):
                if op_seg.startswith("{") and op_seg.endswith("}"):
                    params[op_seg[1:-1]] = actual_seg
                elif op_seg != actual_seg:
                    matched = False
                    break
            if matched:
                return op, params
        return None

    def search(
        self,
        query: str = "",
        *,
        access: str | None = None,
        limit: int = 20,
        offset: int = 0,
    ) -> dict[str, Any]:
        q = query.strip()
        # 精确匹配 "METHOD /path" 时直接返回完整 schema
        parts = q.split(None, 1)
        if len(parts) == 2 and parts[0].upper() in {"GET", "POST", "PUT", "PATCH", "DELETE"}:
            found = self.find(parts[0], parts[1])
            if found is not None and (access is None or found.access == access):
                return {"exact": found.to_detail_dict(), "items": [found.to_summary_dict()], "total": 1}

        words = [w for w in re.split(r"[^a-z0-9\u4e00-\u9fff]+", q.lower()) if w]
        expanded_groups: list[set[str]] = []
        for w in words:
            group = {w}
            if w in SYNONYMS:
                group.update(SYNONYMS[w])
            expanded_groups.append(group)

        scored: list[tuple[int, ApiOperation]] = []
        for op in self.ops:
            if access and op.access != access:
                continue
            if not expanded_groups:
                scored.append((1, op))
                continue
            score = 0
            for group in expanded_groups:
                if any(tok in op.search_tokens for tok in group):
                    score += 3
                elif any(any(t.startswith(tok) for t in op.search_tokens) for tok in group):
                    score += 1
            if score > 0:
                scored.append((score, op))

        scored.sort(key=lambda item: (-item[0], item[1].path, item[1].method))
        total = len(scored)
        sliced = [op.to_summary_dict() for _, op in scored[offset : offset + limit]]
        result: dict[str, Any] = {"items": sliced, "total": total, "offset": offset, "limit": limit}
        if offset + limit < total:
            result["next_offset"] = offset + limit
        return result
