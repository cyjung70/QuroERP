"""Data for the MM purchase flow scenarios: vendor, stock item and customer made through the API.

Each test gets its own records; business keys start with run_id (tester/AGENTS.md §5.6). Partners use tax code NONE
and the default warehouse MAIN (scenario documents MM-TS-001~003).
"""

from __future__ import annotations

import datetime as dt
from collections.abc import Iterator
from dataclasses import dataclass
from typing import Any

import pytest

from quro_tester.api import ApiClient
from quro_tester.data import (
    company_today,
    create_customer,
    create_stock_item,
    create_vendor,
    inventory_setting,
    put_inventory_setting,
    tax_code_id,
    unique_key,
    warehouse_id,
)


@dataclass(frozen=True)
class MmRefs:
    """Values every MM scenario needs: company today, tax code NONE and warehouse MAIN."""

    today: dt.date
    no_tax_id: int
    main_warehouse_id: int


@pytest.fixture
def mm(api: ApiClient) -> MmRefs:
    return MmRefs(today=company_today(api), no_tax_id=tax_code_id(api), main_warehouse_id=warehouse_id(api))


@pytest.fixture
def data_key(run_id: str) -> str:
    """Business key prefix of this test: run_id + a short random part."""
    return unique_key(run_id)


@pytest.fixture
def vendor(api: ApiClient, mm: MmRefs, data_key: str) -> dict[str, Any]:
    return create_vendor(api, f"{data_key}V", mm.no_tax_id)


@pytest.fixture
def vendor2(api: ApiClient, mm: MmRefs, data_key: str, vendor: dict[str, Any]) -> dict[str, Any]:
    """A second vendor in the same (base) currency as vendor."""
    return create_vendor(api, f"{data_key}V2", mm.no_tax_id)


@pytest.fixture
def stock_item(api: ApiClient, data_key: str, base_codes: dict[str, list[str]]) -> dict[str, Any]:
    """An Inventory item with on-hand 0 and moving average cost 0."""
    return create_stock_item(api, data_key, base_codes["ITEM_CLASS"][0])


@pytest.fixture
def customer(api: ApiClient, mm: MmRefs, data_key: str) -> dict[str, Any]:
    return create_customer(api, f"{data_key}C", mm.no_tax_id)


@pytest.fixture
def cost_adjustment_edit(request: pytest.FixtureRequest, api: ApiClient) -> Iterator[None]:
    """Keeps the allowCostAdjustmentEdit setting (MM-BR-420) of the start and puts it back after the test.

    The test changes it with put_inventory_setting; it is company-wide state, so only a serial test may use this.
    """
    if request.node.get_closest_marker("serial") is None:
        pytest.fail("cost_adjustment_edit changes company-wide state: mark the test @pytest.mark.serial")
    original = inventory_setting(api)["allowCostAdjustmentEdit"]
    yield
    put_inventory_setting(api, allowCostAdjustmentEdit=original)


@pytest.fixture
def over_receipt_mode(request: pytest.FixtureRequest, api: ApiClient) -> Iterator[str]:
    """Sets the over-receipt mode (MM-BR-102) given by indirect parametrization, and puts the original back afterwards.

    It changes company-wide state, so only a serial test may use it.
    """
    if request.node.get_closest_marker("serial") is None:
        pytest.fail("over_receipt_mode changes company-wide state: mark the test @pytest.mark.serial")
    mode = request.param
    original = inventory_setting(api)["overReceiptMode"]
    put_inventory_setting(api, overReceiptMode=mode)
    yield mode
    put_inventory_setting(api, overReceiptMode=original)
