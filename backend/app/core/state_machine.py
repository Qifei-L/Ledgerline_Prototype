from __future__ import annotations

from collections.abc import Mapping
from enum import StrEnum
from typing import Generic, TypeVar

from app.core.primitives import ConflictError

S = TypeVar("S", bound=StrEnum)


class DocumentStatus(StrEnum):
    """通用单据生命周期状态（总账凭证、销售发票、采购账单、收付款单等共用）。"""

    DRAFT = "draft"
    POSTED = "posted"
    REVERSED = "reversed"
    VOIDED = "voided"


class StateMachine(Generic[S]):
    """轻量级单据状态机：集中校验可编辑状态与合法流转路径，避免各模块重复写 if/else。"""

    def __init__(
        self,
        *,
        transitions: Mapping[S, frozenset[S]],
        editable_states: frozenset[S],
    ) -> None:
        self._transitions = transitions
        self._editable_states = editable_states

    def can_transition(self, current: S, target: S) -> bool:
        return target in self._transitions.get(current, frozenset())

    def require_transition(self, current: S, target: S, entity_label: str = "单据") -> None:
        if not self.can_transition(current, target):
            raise ConflictError(
                f"{entity_label}当前状态为 '{current.value}'，不允许流转到 '{target.value}'"
            )

    def is_editable(self, current: S) -> bool:
        return current in self._editable_states

    def require_editable(self, current: S, entity_label: str = "单据") -> None:
        if not self.is_editable(current):
            raise ConflictError(
                f"{entity_label}当前状态为 '{current.value}'，已锁定禁止修改或删除"
            )


# 通用可过账单据状态机：
#   draft   -> posted | voided
#   posted  -> reversed
#   reversed / voided 为终态
POSTABLE_DOCUMENT_SM: StateMachine[DocumentStatus] = StateMachine(
    transitions={
        DocumentStatus.DRAFT: frozenset({DocumentStatus.POSTED, DocumentStatus.VOIDED}),
        DocumentStatus.POSTED: frozenset({DocumentStatus.REVERSED}),
        DocumentStatus.REVERSED: frozenset(),
        DocumentStatus.VOIDED: frozenset(),
    },
    editable_states=frozenset({DocumentStatus.DRAFT}),
)
