"""Client of the QuroERP MCP endpoint `/mcp` (docs/architecture/mcp-server.md) through the Python MCP SDK.

The SDK's Streamable HTTP client connects with the caller's internal token (`Authorization: Bearer <JWT>`) and
Accept-Language, both taken from an ApiClient that is already signed in. The server has no MCP sessions (stateless), so
each call opens its own connection: initialize, then the request. The tests are synchronous, so each call runs its own
event loop. Tokens never go into an assert message, a log or a report.
"""

from __future__ import annotations

import asyncio
import json
from collections.abc import Awaitable, Callable
from typing import Any, TypeVar

import httpx
from mcp import ClientSession, types
from mcp.client.streamable_http import streamable_http_client
from mcp.shared._httpx_utils import create_mcp_http_client

from quro_tester.api import ApiClient

PATH = "/mcp"
# A request with no MCP session: what the SDK sends first, used to check the endpoint refuses it without a token
_LIST_TOOLS_REQUEST = {"jsonrpc": "2.0", "id": 1, "method": "tools/list", "params": {}}
_STREAM_ACCEPT = "application/json, text/event-stream"
TIMEOUT = httpx.Timeout(30.0, read=60.0)

T = TypeVar("T")


class McpClient:
    """Tool calls on `/mcp` as the user of an ApiClient: the same token and language (mcp-server.md 4장)."""

    def __init__(self, url: str, headers: dict[str, str]) -> None:
        self.url = url
        self._headers = headers

    @classmethod
    def of(cls, client: ApiClient, lang: str | None = None) -> McpClient:
        """The MCP client of a signed-in ApiClient (or UserClient); lang overrides its Accept-Language."""
        token = client.headers.get("Authorization")
        assert token, "The client is not signed in: no token for /mcp"
        headers = {"Authorization": token, "Accept-Language": lang or client.headers.get("Accept-Language", "en")}
        return cls(endpoint(client), headers)

    def list_tools(self) -> list[types.Tool]:
        """`tools/list`: every tool the server offers, read page by page."""

        async def run(session: ClientSession) -> list[types.Tool]:
            tools: list[types.Tool] = []
            cursor: str | None = None
            while True:
                page = await session.list_tools(cursor=cursor)
                tools.extend(page.tools)
                cursor = page.nextCursor
                if not cursor:
                    return tools

        return self._run(run)

    def call_tool(self, name: str, arguments: dict[str, Any] | None = None) -> types.CallToolResult:
        """`tools/call`. A tool error comes back as a result with isError true, not as an exception."""

        async def run(session: ClientSession) -> types.CallToolResult:
            return await session.call_tool(name, arguments or {})

        return self._run(run)

    def _run(self, action: Callable[[ClientSession], Awaitable[T]]) -> T:
        async def main() -> T:
            async with (
                create_mcp_http_client(headers=self._headers, timeout=TIMEOUT) as http,
                streamable_http_client(self.url, http_client=http, terminate_on_close=False) as (read, write, _),
                ClientSession(read, write) as session,
            ):
                await session.initialize()
                return await action(session)

        return asyncio.run(main())


def endpoint(client: ApiClient) -> str:
    """The absolute `/mcp` address on the client's API host."""
    return str(client.base_url).rstrip("/") + PATH


def post_without_token(client: ApiClient) -> httpx.Response:
    """POST `tools/list` to `/mcp` with no Authorization header (BC-BR-696: 401 before any MCP work)."""
    headers = {"Accept": _STREAM_ACCEPT, "Accept-Language": client.headers.get("Accept-Language", "en")}
    with httpx.Client(timeout=TIMEOUT) as anonymous:
        return anonymous.post(endpoint(client), json=_LIST_TOOLS_REQUEST, headers=headers)


def structured(result: types.CallToolResult) -> dict[str, Any]:
    """The JSON object of a tool result: structuredContent, else the JSON text of the first text block."""
    if isinstance(result.structuredContent, dict):
        return result.structuredContent
    for block in result.content:
        if isinstance(block, types.TextContent):
            value = json.loads(block.text)
            if isinstance(value, dict):
                return value
    raise AssertionError("The tool result has no JSON object")


def tool_error_code(result: types.CallToolResult) -> str | None:
    """The error code of a tool error (isError true), None for a successful result (mcp-server.md 3장 "오류")."""
    if not result.isError:
        return None
    code = structured(result).get("code")
    return code if isinstance(code, str) else None


def result_text(result: types.CallToolResult) -> str:
    """Every text block of a tool result, joined: for checks that no data leaks into an error."""
    return "\n".join(block.text for block in result.content if isinstance(block, types.TextContent))
