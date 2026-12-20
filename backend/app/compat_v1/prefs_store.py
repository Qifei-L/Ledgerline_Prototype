"""V1 前端 UI 偏好与模块开关轻量内存存储（不改动核心数据库表结构）。"""

from __future__ import annotations

from datetime import datetime, timezone
from typing import Any

from app.compat_v1.middleware import stable_uuid


def _now_iso() -> str:
    return datetime.now(timezone.utc).isoformat()


# key: user_id -> UserPreferences dict
_USER_PREFS: dict[str, dict[str, Any]] = {}

# key: (user_id, book_code) -> UserBookPreferences dict
_BOOK_PREFS: dict[tuple[str, str], dict[str, Any]] = {}

# key: (user_id, book_code) -> {"favorite": bool, "last_opened_at": str | None}
_BOOK_USAGE: dict[tuple[str, str], dict[str, Any]] = {}

# key: book_code -> dict[module_key, enabled]
_BOOK_MODULES: dict[str, dict[str, bool]] = {}

DEFAULT_MODULES: list[tuple[str, bool, list[str]]] = [
    ("ar_ap", True, []),
    ("bank", True, []),
    ("tax", True, []),
    ("inventory", True, []),
    ("trade", True, ["ar_ap", "inventory"]),
    ("assets", True, []),
    ("projects", False, []),
    ("mfg", False, ["inventory"]),
    ("service", False, ["ar_ap"]),
]


def get_user_prefs(user_id: str) -> dict[str, Any]:
    pref = _USER_PREFS.get(user_id)
    if pref is None:
        pref = {
            "user_id": stable_uuid("user", user_id),
            "locale": "zh-CN",
            "theme": "light",
            "timezone": "UTC",
            "date_format": "YYYY-MM-DD",
            "number_format": "1,234.56",
            "default_book_code": "DEFAULT",
            "ui_settings": {},
            "updated_at": _now_iso(),
        }
        _USER_PREFS[user_id] = pref
    return pref


def patch_user_prefs(user_id: str, patch: dict[str, Any]) -> dict[str, Any]:
    pref = get_user_prefs(user_id)
    for k in ("locale", "theme", "timezone", "date_format", "number_format", "default_book_code", "ui_settings"):
        if k in patch:
            pref[k] = patch[k]
    pref["updated_at"] = _now_iso()
    return pref


def get_book_prefs(user_id: str, book_code: str) -> dict[str, Any]:
    key = (user_id, book_code.upper())
    pref = _BOOK_PREFS.get(key)
    if pref is None:
        pref = {
            "user_id": stable_uuid("user", user_id),
            "book_id": stable_uuid("book", book_code.upper()),
            "bookmarks": [],
            "hidden_menu_keys": [],
            "home_page": None,
            "list_layouts": {},
            "pinned_reports": [],
            "profile_id": None,
            "saved_views": {},
            "work_date": None,
            "updated_at": _now_iso(),
        }
        _BOOK_PREFS[key] = pref
    return pref


def patch_book_prefs(user_id: str, book_code: str, patch: dict[str, Any]) -> dict[str, Any]:
    pref = get_book_prefs(user_id, book_code)
    for k in (
        "bookmarks",
        "hidden_menu_keys",
        "home_page",
        "list_layouts",
        "pinned_reports",
        "profile_id",
        "saved_views",
        "work_date",
    ):
        if k in patch:
            pref[k] = patch[k]
    pref["updated_at"] = _now_iso()
    return pref


def get_book_usage(user_id: str, book_code: str) -> dict[str, Any]:
    key = (user_id, book_code.upper())
    usage = _BOOK_USAGE.get(key)
    if usage is None:
        usage = {
            "book_id": stable_uuid("book", book_code.upper()),
            "favorite": False,
            "last_opened_at": None,
        }
        _BOOK_USAGE[key] = usage
    return usage


def set_book_favorite(user_id: str, book_code: str, favorite: bool) -> dict[str, Any]:
    usage = get_book_usage(user_id, book_code)
    usage["favorite"] = bool(favorite)
    return usage


def mark_book_opened(user_id: str, book_code: str) -> dict[str, Any]:
    usage = get_book_usage(user_id, book_code)
    usage["last_opened_at"] = _now_iso()
    return usage


def get_book_modules(book_code: str) -> dict[str, Any]:
    code = book_code.upper()
    overrides = _BOOK_MODULES.get(code, {})
    return {
        "modules": [
            {
                "key": key,
                "enabled": overrides.get(key, default_enabled),
                "dependencies": deps,
            }
            for key, default_enabled, deps in DEFAULT_MODULES
        ],
        "switch_blocked_accounts": [],
        "version": 1,
    }


def set_book_modules(book_code: str, updates: dict[str, bool]) -> dict[str, Any]:
    code = book_code.upper()
    cur = _BOOK_MODULES.setdefault(code, {})
    for k, v in updates.items():
        cur[k] = bool(v)
    return get_book_modules(code)
