from __future__ import annotations

from typing import Any

from fastapi import APIRouter, Depends, Request
from pydantic import BaseModel, Field

from app.core.primitives import DomainError
from app.infra.auth import ClientType, CurrentUser, get_current_user
from app.modules.gateway.dispatcher import default_dispatcher, visible_tool_definitions

router = APIRouter(prefix="/api/v1/gateway", tags=["AI & MCP Gateway"])


class GatewayExecuteIn(BaseModel):
    tool: str = Field(..., min_length=1, max_length=64)
    arguments: dict[str, Any] = Field(default_factory=dict)
    read_only_mode: bool = False


class McpJsonRpcRequest(BaseModel):
    jsonrpc: str = "2.0"
    id: str | int | None = None
    method: str
    params: dict[str, Any] = Field(default_factory=dict)


@router.get("/tools")
def list_gateway_tools(user: CurrentUser = Depends(get_current_user)) -> dict[str, Any]:
    """返回当前身份可见的 5 个元工具定义（前端 AI 对话框与 MCP 共用）。"""
    return {
        "actor": user.effective_actor(),
        "read_only": user.read_only,
        "tools": visible_tool_definitions(user),
    }


@router.post("/execute")
async def execute_gateway_tool(
    payload: GatewayExecuteIn,
    request: Request,
    user: CurrentUser = Depends(get_current_user),
) -> dict[str, Any]:
    """前端 AI 对话框调用入口：自动标记 [ai_chat] 通道（若已是 mcp 则保留）并支持只读降权。"""
    effective_client = user.client_type if user.client_type == ClientType.MCP else ClientType.AI_CHAT
    scoped_user = user.narrow_for_agent(
        client_type=effective_client,
        read_only=payload.read_only_mode,
    )
    return await default_dispatcher.execute(
        request.app, scoped_user, payload.tool, payload.arguments
    )


@router.post("/mcp")
async def mcp_jsonrpc_endpoint(
    rpc: McpJsonRpcRequest,
    request: Request,
    user: CurrentUser = Depends(get_current_user),
) -> dict[str, Any]:
    """
    MCP JSON-RPC 2.0 端点（initialize / tools/list / tools/call）：
    底层直接复用同一个 GatewayDispatcher，保证与前端 AI 对话框 100% 同一套工具与权限。
    """
    mcp_user = user.narrow_for_agent(client_type=ClientType.MCP)

    if rpc.method == "initialize":
        return {
            "jsonrpc": "2.0",
            "id": rpc.id,
            "result": {
                "protocolVersion": "2024-11-05",
                "serverInfo": {"name": "ledgerline-mcp", "version": "0.1.0"},
                "capabilities": {"tools": {"listChanged": False}},
            },
        }

    if rpc.method == "tools/list":
        return {
            "jsonrpc": "2.0",
            "id": rpc.id,
            "result": {"tools": visible_tool_definitions(mcp_user)},
        }

    if rpc.method == "tools/call":
        tool_name = str(rpc.params.get("name") or "")
        arguments = rpc.params.get("arguments") or {}
        try:
            data = await default_dispatcher.execute(request.app, mcp_user, tool_name, arguments)
            return {
                "jsonrpc": "2.0",
                "id": rpc.id,
                "result": {
                    "isError": False,
                    "structuredContent": data,
                },
            }
        except DomainError as exc:
            return {
                "jsonrpc": "2.0",
                "id": rpc.id,
                "result": {
                    "isError": True,
                    "status": exc.status_code,
                    "message": exc.message,
                },
            }

    return {
        "jsonrpc": "2.0",
        "id": rpc.id,
        "error": {"code": -32601, "message": f"Method not found: {rpc.method}"},
    }
