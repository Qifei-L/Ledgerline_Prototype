from __future__ import annotations

from dataclasses import dataclass
from enum import StrEnum
import hashlib
import json
import secrets
from threading import Lock
import time
from typing import Any

CONFIRM_TTL_SECONDS = 15 * 60


class VerifyOutcome(StrEnum):
    READY = "ready"
    ALREADY_POSTED = "already_posted"
    INVALID = "invalid"


@dataclass
class _IssuedToken:
    fingerprint: str
    expires_at: float
    completed: Any | None = None
    expected_version: int | None = None


def _canonicalize(val: Any) -> Any:
    if isinstance(val, dict):
        return {k: _canonicalize(val[k]) for k in sorted(val.keys())}
    if isinstance(val, list):
        return [_canonicalize(item) for item in val]
    return val


class ConfirmationStore:
    """
    对齐 Rust apps/mcp/src/confirm.rs：
    - 15 分钟有效期的 cfm_... 确认令牌；
    - 绑定 caller_id + tool_name + 规范化参数指纹（防确认后篡改参数或跨人复用）；
    - 记录目标版本号（可选）并缓存已执行结果实现幂等重放。
    """

    def __init__(self, ttl_seconds: int = CONFIRM_TTL_SECONDS) -> None:
        self._ttl = ttl_seconds
        self._lock = Lock()
        self._pending: dict[str, _IssuedToken] = {}

    @staticmethod
    def fingerprint(caller_id: str, tool_name: str, args: dict[str, Any]) -> str:
        clean = {k: v for k, v in args.items() if k not in {"confirm", "confirmation_token"}}
        canonical = json.dumps(_canonicalize(clean), separators=(",", ":"), ensure_ascii=False)
        raw = f"{caller_id}|{tool_name}|{canonical}".encode("utf-8")
        return hashlib.sha256(raw).hexdigest()

    def issue(self, fingerprint: str, *, expected_version: int | None = None) -> str:
        token = f"cfm_{secrets.token_hex(16)}"
        now = time.monotonic()
        with self._lock:
            expired = [k for k, v in self._pending.items() if v.expires_at <= now]
            for k in expired:
                del self._pending[k]
            self._pending[token] = _IssuedToken(
                fingerprint=fingerprint,
                expires_at=now + self._ttl,
                expected_version=expected_version,
            )
        return token

    def verify(self, token: str, fingerprint: str) -> tuple[VerifyOutcome, Any | None]:
        now = time.monotonic()
        with self._lock:
            item = self._pending.get(token)
            if item is None or item.expires_at <= now or item.fingerprint != fingerprint:
                return VerifyOutcome.INVALID, None
            if item.completed is not None:
                return VerifyOutcome.ALREADY_POSTED, item.completed
            return VerifyOutcome.READY, None

    def record_posted(self, token: str, result: Any) -> None:
        with self._lock:
            item = self._pending.get(token)
            if item is not None:
                item.completed = result
