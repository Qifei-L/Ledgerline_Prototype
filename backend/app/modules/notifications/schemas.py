from __future__ import annotations

from datetime import datetime

from pydantic import BaseModel, ConfigDict, Field


class NotificationCreate(BaseModel):
    user_id: str = Field(..., min_length=1, max_length=50)
    event_type: str = Field(default="notification_created", min_length=1, max_length=40)
    title: str = Field(..., min_length=1, max_length=120)
    body: str = Field(default="", max_length=2000)
    record_kind: str | None = Field(default=None, max_length=40)
    record_id: str | None = Field(default=None, max_length=50)
    route_hint: str | None = Field(default=None, max_length=200)


class NotificationOut(BaseModel):
    model_config = ConfigDict(from_attributes=True)

    id: int
    user_id: str
    event_type: str
    title: str
    body: str
    record_kind: str | None
    record_id: str | None
    route_hint: str | None
    read_at: datetime | None
    created_at: datetime


class UnreadCountOut(BaseModel):
    user_id: str | None
    unread_count: int


class MarkAllReadOut(BaseModel):
    user_id: str | None
    updated_count: int
