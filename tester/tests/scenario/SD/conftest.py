"""Data for the SD sales flow scenarios: vendor, items, customer and stock made through the API.

Each test gets its own records; business keys start with run_id (tester/AGENTS.md §5.6). Partners use tax code NONE and
prices are whole numbers, so a US and a KR test DB give the same results (architecture.md "국가"). Stock goes into the
default warehouse MAIN through direct goods receipts (scenario documents SD-TS-001~005, "사전 데이터").
"""

from __future__ import annotations

import datetime as dt
from collections.abc import Callable
from dataclasses import dataclass
from typing import Any

import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    company_today,
    create_customer,
    create_goods_receipt,
    create_item,
    create_vendor,
    expect,
    receipt_line,
    tax_code_id,
    unique_key,
    warehouse_id,
)


@dataclass(frozen=True)
class SdRefs:
    """Values every SD scenario needs: company today, tax code NONE and warehouse MAIN."""

    today: dt.date
    no_tax_id: int
    main_warehouse_id: int


@pytest.fixture
def sd(api: ApiClient) -> SdRefs:
    return SdRefs(today=company_today(api), no_tax_id=tax_code_id(api), main_warehouse_id=warehouse_id(api))


@pytest.fixture
def data_key(run_id: str) -> str:
    """Business key prefix of this test: run_id + a short random part (15 characters; item codes add 1-2 more)."""
    return unique_key(run_id)


@pytest.fixture
def vendor(api: ApiClient, sd: SdRefs, data_key: str) -> dict[str, Any]:
    return create_vendor(api, f"{data_key}V", sd.no_tax_id)


@pytest.fixture
def customer(api: ApiClient, sd: SdRefs, data_key: str) -> dict[str, Any]:
    """Customer C: default tax code NONE, no trade currency (the base currency), default billing flow SHIP_AND_BILL."""
    return create_customer(api, f"{data_key}C", sd.no_tax_id)


@pytest.fixture
def new_item(api: ApiClient, data_key: str, base_codes: dict[str, list[str]]) -> Callable[[str, str], dict[str, Any]]:
    """Makes a taxable item of a type: `new_item("I", "INVENTORY")` has the item code data_key + "I"."""

    def make(suffix: str, item_type: str) -> dict[str, Any]:
        return create_item(api, f"{data_key}{suffix}", base_codes["ITEM_CLASS"][0], item_type)

    return make


@pytest.fixture
def receive(api: ApiClient, sd: SdRefs, vendor: dict[str, Any]) -> Callable[..., dict[str, Any]]:
    """Receives stock into MAIN on one direct goods receipt: `receive((item_id, qty, price), ...)`."""

    def make(*lines: tuple[int, int, int]) -> dict[str, Any]:
        main = sd.main_warehouse_id
        request_lines = [receipt_line(item, qty, prc, main) for item, qty, prc in lines]
        return expect(create_goods_receipt(api, vendor["id"], sd.today, main, request_lines), 201)

    return make


@pytest.fixture
def stock_item(
    new_item: Callable[[str, str], dict[str, Any]], receive: Callable[..., dict[str, Any]]
) -> dict[str, Any]:
    """Inventory item I with 20 received at 5: on-hand 20, moving average cost 5 (SD-TS-001 "사전 데이터" 4)."""
    item = new_item("I", "INVENTORY")
    receive((item["id"], 20, 5))
    return item


@pytest.fixture
def service_item(new_item: Callable[[str, str], dict[str, Any]]) -> dict[str, Any]:
    """Service item SV: billed on direct invoice lines, keeps no stock (SD-BR-116)."""
    return new_item("SV", "SERVICE")
