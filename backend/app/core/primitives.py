from __future__ import annotations

import re
from decimal import Decimal, ROUND_DOWN, ROUND_HALF_EVEN, ROUND_HALF_UP, ROUND_UP
from enum import StrEnum
from typing import NewType

AccountId = NewType("AccountId", int)
EntryNo = NewType("EntryNo", int)
TransactionNo = NewType("TransactionNo", int)
RegisterNo = NewType("RegisterNo", int)
DimensionSetId = NewType("DimensionSetId", int)

_CODE_RE = re.compile(r"^[A-Z0-9._-]{1,20}$")
_CCY_RE = re.compile(r"^[A-Z0-9]{1,10}$")


class DomainError(Exception):
    """领域层基础异常，由全局 FastAPI 异常处理器映射为统一 HTTP 状态码。"""

    def __init__(self, message: str, status_code: int = 400) -> None:
        super().__init__(message)
        self.message = message
        self.status_code = status_code


class AuthenticationError(DomainError):
    def __init__(self, message: str) -> None:
        super().__init__(message, status_code=401)


class PermissionDeniedError(DomainError):
    def __init__(self, message: str) -> None:
        super().__init__(message, status_code=403)


class NotFoundError(DomainError):
    def __init__(self, message: str) -> None:
        super().__init__(message, status_code=404)


class ConflictError(DomainError):
    def __init__(self, message: str) -> None:
        super().__init__(message, status_code=409)


class ValidationError(DomainError):
    def __init__(self, message: str) -> None:
        super().__init__(message, status_code=422)


def normalize_code(raw: str, field_name: str = "code") -> str:
    """规范化 BC 业务编号：去首尾空格、转大写、限 1..=20 位 ASCII 字母/数字/.-_。"""
    value = raw.strip().upper()
    if not _CODE_RE.match(value):
        raise ValidationError(
            f"{field_name} 必须为 1~20 位字母、数字或 '-', '.', '_'，收到: {raw!r}"
        )
    return value


def normalize_currency_code(raw: str, field_name: str = "currency_code") -> str:
    """规范化币种代码：去首尾空格、转大写、限 1..=10 位字母或数字（如 USD、KHR）。"""
    value = raw.strip().upper()
    if not _CCY_RE.match(value):
        raise ValidationError(f"{field_name} 必须为 1~10 位字母或数字，收到: {raw!r}")
    return value


class RoundingMode(StrEnum):
    HALF_AWAY_FROM_ZERO = "half_away_from_zero"
    HALF_EVEN = "half_even"
    UP = "up"
    DOWN = "down"

    def decimal_mode(self) -> str:
        return {
            RoundingMode.HALF_AWAY_FROM_ZERO: ROUND_HALF_UP,
            RoundingMode.HALF_EVEN: ROUND_HALF_EVEN,
            RoundingMode.UP: ROUND_UP,
            RoundingMode.DOWN: ROUND_DOWN,
        }[self]


class RoundingPrecision:
    """BC 风格任意步长舍入精度（如 0.01、0.05、1），替代写死的 10 的幂次小数位。"""

    def __init__(self, step: Decimal) -> None:
        if step <= 0:
            raise ValidationError(f"舍入精度必须大于 0，收到: {step}")
        self.step = step.normalize()

    def round(self, amount: Decimal, mode: RoundingMode = RoundingMode.HALF_AWAY_FROM_ZERO) -> Decimal:
        units = (amount / self.step).quantize(Decimal("1"), rounding=mode.decimal_mode())
        return (units * self.step).normalize()

    def is_aligned(self, amount: Decimal) -> bool:
        return (amount % self.step) == 0


def split_debit_credit(amount: Decimal, correction: bool) -> tuple[Decimal, Decimal]:
    """BC 核心借贷拆分：恒满足 debit_amount - credit_amount == amount。"""
    if amount == 0:
        return Decimal(0), Decimal(0)
    if not correction:
        return (amount, Decimal(0)) if amount > 0 else (Decimal(0), -amount)
    return (amount, Decimal(0)) if amount < 0 else (Decimal(0), -amount)
