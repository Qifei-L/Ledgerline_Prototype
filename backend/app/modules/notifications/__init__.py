"""通知模块公开契约：其他模块仅可通过此入口或 app.infra.events 交互。"""

from app.modules.notifications.service import create_notification, register_event_listeners

__all__ = [
    "create_notification",
    "register_event_listeners",
]
