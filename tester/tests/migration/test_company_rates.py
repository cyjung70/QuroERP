"""MG-TS-003: the company, company key and localization defaults, exchange rates and the closing month.

Only step 5 makes data through the API (an item and a refused unplanned receipt); every other step reads (db fixture
SELECT, GET). Runs only on the migration test DB (`-m migration`), never in CI. The error step runs in ko and en
(error_lang).
"""

from __future__ import annotations

import datetime as dt
from decimal import Decimal
from typing import Any

import pytest
from psycopg import sql

from quro_tester.api import ApiClient
from quro_tester.data import (
    LOCALIZATION,
    create_stock_item,
    expect,
    expect_problem,
    unique_key,
    warehouse_id,
)
from quro_tester.migration import COMPANY_CODE, company_id, rows, scalar

CODES = "/api/bc/codes"
EXCHANGE_RATES = "/api/bc/exchange-rates"
UNPLANNED_RECEIPTS = "/api/mm/unplanned-receipts"

COMPANY_SQL = """
SELECT company_code, country_code, base_currency_code, default_lang_code, tax_calc_mode, default_billing_flow,
       date_format, use_yn, close_year_month
FROM bc_company
"""
COMPANY = {
    "company_code": COMPANY_CODE,
    "country_code": "US",
    "base_currency_code": "USD",
    "default_lang_code": "en",
    "tax_calc_mode": "DOCUMENT",
    "default_billing_flow": "SHIP_AND_BILL",
    "date_format": "MM/dd/yyyy",
    "use_yn": True,
    "close_year_month": "200908",
}

RATES_SQL = """
SELECT currency_code, count(*) AS n, min(rate_dt) AS first_dt, max(rate_dt) AS last_dt, sum(rate) AS total
FROM bc_exchange_rate
GROUP BY currency_code
ORDER BY currency_code
"""
RATE_FROM = dt.date(2008, 1, 6)
RATE_TO = dt.date(2008, 12, 1)
RATES = [
    {"currency_code": "IDR", "n": 21, "first_dt": RATE_FROM, "last_dt": RATE_TO, "total": Decimal("0.1865774658")},
    {"currency_code": "KRW", "n": 21, "first_dt": RATE_FROM, "last_dt": RATE_TO, "total": Decimal("0.0168143880")},
]
SAMPLE_RATE_SQL = "SELECT rate FROM bc_exchange_rate WHERE currency_code = %s AND rate_dt = %s"
SAMPLE_RATE = ("IDR", dt.date(2008, 1, 7), Decimal("0.0001031992"))

# Step 5: a month before the first month not closed yet (200908)
CLOSED_MONTH_DATE = dt.date(2009, 8, 15)
MOVEMENTS_SQL = "SELECT count(*) FROM mm_goods_movement WHERE item_id = %s"

CLOSING_SQL = "SELECT min(from_dt) AS first_from, max(close_dt) AS last_close FROM sd_sales_order_closing"
CLOSING = {"first_from": dt.date(2009, 3, 8), "last_close": dt.date(2009, 6, 30)}

# Step 7: company tables with migrated rows (shared and translation tables have no company key)
COMPANY_TABLES = (
    "sys_code_major",
    "sys_code_minor",
    "sys_role",
    "sys_ui_setting",
    "sd_discount_rate",
    "bc_business_place",
    "bc_warehouse",
    "bc_exchange_rate",
    "sys_menu",
    "sys_role_menu",
    "sys_app_user",
    "sys_user_login_log",
    "sd_sales_order_closing",
)


def _first_code(api: ApiClient, major: str) -> str:
    in_use = [c["minorCode"] for c in expect(api.get(CODES, params={"majorCode": major}), 200) if c["useYn"]]
    assert in_use, f"No {major} code in use in the migration test DB"
    return in_use[0]


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-003")
@pytest.mark.br("BC-BR-301")
@pytest.mark.br("BC-BR-312")
@pytest.mark.br("BC-BR-313")
@pytest.mark.br("BC-BR-438")
@pytest.mark.br("MM-BR-004")
def test_migrated_company_keeps_install_localization_and_closing_month(db):
    # 1
    assert rows(db, COMPANY_SQL) == [COMPANY]


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-003")
@pytest.mark.br("BC-BR-312")
@pytest.mark.br("BC-BR-313")
@pytest.mark.br("BC-BR-314")
def test_localization_api_returns_us_company_defaults(api):
    # 2
    loc = expect(api.get(LOCALIZATION), 200)
    assert loc["countryCode"] == "US"
    assert loc["baseCurrencyCode"] == "USD"
    assert loc["defaultLangCode"] == "en"
    assert loc["taxCalcMode"] == "DOCUMENT"
    usd = [c for c in loc["currencies"] if c["currencyCode"] == "USD"]
    assert len(usd) == 1
    assert usd[0]["decimals"] == 2


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-003")
@pytest.mark.br("BC-BR-411")
@pytest.mark.br("SD-BR-909")
def test_migrated_exchange_rates_inverted_per_currency(db):
    # 3. Base currency amount per 1 unit, 10 decimals: one AS IS date row became an IDR and a KRW row
    assert rows(db, RATES_SQL) == RATES
    currency, rate_dt, rate = SAMPLE_RATE
    assert scalar(db, SAMPLE_RATE_SQL, currency, rate_dt) == rate


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-003")
@pytest.mark.br("BC-BR-411")
def test_exchange_rate_api_lists_2008_rates_newest_first(api):
    # 4
    r = api.get(EXCHANGE_RATES, params={"from": "2008-01-01", "to": "2008-12-31"})
    found = expect(r, 200)
    assert len(found) == 42
    dates = [row["rateDt"] for row in found]
    assert dates == sorted(dates, reverse=True)


@pytest.fixture
def receipt_request(api: ApiClient, run_id: str) -> dict[str, Any]:
    """A new stock item and an unplanned receipt of 1 x 1 dated in a closed month, in warehouse MAIN."""
    item = create_stock_item(api, unique_key(run_id), _first_code(api, "ITEM_CLASS"))
    return {
        "urDt": CLOSED_MONTH_DATE.isoformat(),
        "dept": _first_code(api, "DEPARTMENT"),
        "requestor": f"{run_id} TESTER",
        "warehouseId": warehouse_id(api),
        "lines": [{"itemId": item["id"], "urQty": 1, "urAmt": 1}],
    }


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-003")
@pytest.mark.br("MM-BR-004")
def test_unplanned_receipt_in_closed_month_rejected(db, error_lang, receipt_request):
    # 5. The migrated closing month blocks stock movements before 2009-08, and no movement is written
    r = error_lang.post(UNPLANNED_RECEIPTS, json=receipt_request)
    expect_problem(r, 422, "MM-E-002")
    item_id = receipt_request["lines"][0]["itemId"]
    assert scalar(db, MOVEMENTS_SQL, item_id) == 0


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-003")
@pytest.mark.br("SD-BR-909")
def test_sales_order_closing_history_period(db):
    # 6
    assert rows(db, CLOSING_SQL) == [CLOSING]


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-003")
@pytest.mark.br("BC-BR-301")
@pytest.mark.parametrize("table", COMPANY_TABLES)
def test_migrated_rows_belong_to_main_company(db, table):
    # 7
    main = company_id(db)
    assert main is not None, f"Company {COMPANY_CODE} is not in the migration test DB"
    query = sql.SQL("SELECT count(*) FROM {} WHERE company_id IS DISTINCT FROM %s").format(sql.Identifier(table))
    assert scalar(db, query, main) == 0, f"{table}: rows outside company {COMPANY_CODE}"
