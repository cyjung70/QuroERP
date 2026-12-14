"""BC-TS-008 field policy: the company country hides fields and shows required markers on the customer and vendor
screens, and the save API checks with the same policy (BC-BR-430, BC-BR-432, BC-BR-434).

Expected values come from the scenario's US or KR column (QURO_COUNTRY), which are the country pack values of
docs/architecture/field-policy.md 4. Screens are checked in the DOM (data-testid, required marker class), never by
pixels.
"""

from __future__ import annotations

from collections.abc import Callable, Iterator
from typing import Any

import pytest

from quro_tester.api import ApiClient
from quro_tester.config import Settings
from quro_tester.data import CUSTOMERS, code_in_use, expect, expect_problem, tax_code_id, unique_key
from quro_tester.pages.customer import CustomerPage
from quro_tester.pages.single import SinglePage, switch_language
from quro_tester.pages.vendor import VendorPage

FIELD_POLICIES = "/api/bc/field-policies"
STATE_SQL = "SELECT state FROM bc_customer WHERE id = %s"

# Step 4 inputs: the zip code of the company country, and a state that a KR company ignores (HIDDEN)
ZIP_CODES = {"US": "10001", "KR": "06236"}
STATE = "NY"
STATE_KEY = "Sd.Customer.State"
ZIP_KEY = "Sd.Customer.ZipCode"

# The fields of UpdateCustomerRequest: the update replaces them all, so step 7 sends them as read
CUSTOMER_FIELDS = (
    "shipName",
    "contact",
    "contact2",
    "phone1",
    "phone2",
    "phone3",
    "faxNo",
    "email",
    "rep",
    "priceLevel",
    "freightCharge",
    "remarks",
    "memo2",
    "memo3",
    "terms",
    "validFlag",
    "addr1",
    "addr2",
    "city",
    "state",
    "country",
    "zipCode",
    "shipAddr1",
    "shipAddr2",
    "shipCity",
    "shipState",
    "shipCountry",
    "shipZipCode",
    "shipPhone",
    "shipFax",
    "creditLimit",
    "dcStatus",
    "startDt",
    "billingFlow",
    "currencyCode",
    "taxCodeId",
    "taxPartyType",
    "businessRegNo",
    "ceoName",
    "businessType",
    "businessItem",
    "taxIncluded",
)

pytestmark = [pytest.mark.e2e, pytest.mark.ts("BC-TS-008")]


@pytest.fixture
def pack_only(api: ApiClient) -> None:
    """Prerequisite: no company override (bc_field_policy), so the screens and the API follow the country pack."""
    for screen in ("Sd.Customer", "Mm.Vendor"):
        rows = expect(api.get(FIELD_POLICIES, params={"screen": screen}), 200)
        overridden = sorted(row["fieldKey"] for row in rows if row["source"] == "Company")
        assert not overridden, f"{screen} has company overrides {overridden}; BC-TS-008 expects the country pack only"


@pytest.fixture
def customer_request(
    api: ApiClient, settings: Settings, run_id: str, base_codes: dict[str, list[str]]
) -> dict[str, Any]:
    """A new customer's required fields without state and zip code (step 3). The name carries the run ID."""
    request: dict[str, Any] = {
        "cName": f"{unique_key(run_id)} FP CUSTOMER",
        "shipName": "FIELD POLICY",
        "phone1": "555-0100",
        "rep": base_codes["SALES_REP"][0],
        "terms": code_in_use(api, "TERMS"),
        "taxCodeId": tax_code_id(api),
        "state": None,
        "zipCode": None,
    }
    if settings.country == "KR":
        # SD-BR-332: a VAT company's customer has a tax party type; an individual needs no business registration
        request["taxPartyType"] = "INDIVIDUAL"
    return request


@pytest.fixture
def new_customer(api: ApiClient) -> Iterator[Callable[[dict[str, Any]], dict[str, Any]]]:
    """Creates customers through the API (step 4) and takes each out of use at the end, also on failure (step 7)."""
    created: list[int] = []

    def create(request: dict[str, Any]) -> dict[str, Any]:
        customer = expect(api.post(CUSTOMERS, json=request), 201)
        created.append(customer["id"])
        return customer

    yield create
    for customer_id in created:
        read = expect(api.get(f"{CUSTOMERS}/{customer_id}"), 200)
        update = {field: read.get(field) for field in CUSTOMER_FIELDS}
        update["validFlag"] = "N"
        update["updatedAt"] = read["updatedAt"]
        changed = expect(api.put(f"{CUSTOMERS}/{customer_id}", json=update), 200)
        assert changed["validFlag"] == "N"


def _complete(request: dict[str, Any], country: str) -> dict[str, Any]:
    """Step 4 input: step 3 + the company country's zip code + state NY."""
    return {**request, "zipCode": ZIP_CODES[country], "state": STATE}


def _expect_country_layout(screen: SinglePage, country: str, state: str, zip_code: str, business_reg_no: str) -> None:
    """Step 1 (customer) and step 6 (vendor): the country pack layout of the address and business fields."""
    if country == "US":
        screen.expect_shown(state)
        screen.expect_required(state)
        screen.expect_absent(business_reg_no)
    else:
        screen.expect_absent(state)
        screen.expect_shown(business_reg_no)
        screen.expect_not_required(business_reg_no)
    screen.expect_shown(zip_code)
    screen.expect_required(zip_code)


@pytest.mark.br("BC-BR-430")
@pytest.mark.parametrize("ui_lang", ["en", "ko"])
def test_customer_new_fields_follow_company_country_in_each_language(page, settings, pack_only, ui_lang):
    # 1, 2: the field layout is the company country's in both languages; only the labels change
    switch_language(page, ui_lang)
    customer = CustomerPage(page).open().new()

    _expect_country_layout(customer, settings.country, customer.STATE, customer.ZIP_CODE, customer.BUSINESS_REG_NO)


@pytest.mark.br("BC-BR-430")
def test_customer_tax_exemption_area_follows_company_country(page, settings, pack_only, customer_request, new_customer):
    # 1: the exemption certificate area (Sd.Customer.TaxExemptions) is under the form of a saved customer only, so the
    # check opens a customer made through the API: shown for US, not drawn for KR
    saved = new_customer(_complete(customer_request, settings.country))
    customer = CustomerPage(page).open().find(saved["cName"])

    if settings.country == "US":
        customer.expect_shown(customer.TAX_EXEMPTIONS)
    else:
        customer.expect_absent(customer.TAX_EXEMPTIONS)


@pytest.mark.br("BC-BR-432")
def test_customer_save_refuses_empty_required_policy_field(error_lang, settings, pack_only, customer_request):
    # 3: the save API checks the same policy; it reports one empty REQUIRED field per request (BC-E-432 + label key)
    if settings.country == "US":
        expected = {STATE_KEY, ZIP_KEY}
        cases = [
            (customer_request, expected),
            ({**customer_request, "state": STATE}, {ZIP_KEY}),
            ({**customer_request, "zipCode": ZIP_CODES["US"]}, {STATE_KEY}),
        ]
    else:
        # The state is HIDDEN in KR: only the zip code is required, with or without a state in the request
        expected = {ZIP_KEY}
        cases = [(customer_request, expected), ({**customer_request, "state": STATE}, expected)]

    reported = set()
    for request, allowed in cases:
        problem = expect_problem(error_lang.post(CUSTOMERS, json=request), 422, "BC-E-432")
        assert problem["args"], "BC-E-432 without the field label key"
        assert problem["args"][0] in allowed, f"{problem['args']} not in {sorted(allowed)}"
        reported.add(problem["args"][0])
    assert reported == expected


@pytest.mark.br("BC-BR-434")
def test_customer_save_ignores_hidden_state(api, db, settings, pack_only, customer_request, new_customer):
    # 4: saved; a KR company ignores the state (HIDDEN) and stores NULL
    saved = new_customer(_complete(customer_request, settings.country))
    expected_state = STATE if settings.country == "US" else None
    assert saved["state"] == expected_state
    with db.cursor() as cur:
        cur.execute(STATE_SQL, (saved["id"],))
        assert cur.fetchone() == (expected_state,)

    # 5: the read gives the same state; a HIDDEN field is null in the response
    read = expect(api.get(f"{CUSTOMERS}/{saved['id']}"), 200)
    assert read["state"] == expected_state
    # 7: the new_customer fixture takes the customer out of use after the test, also when it failed


@pytest.mark.br("BC-BR-430")
def test_vendor_new_fields_follow_company_country(page, settings, pack_only):
    # 6: the vendor screen has the customer screen's layout (Mm.Vendor.*)
    vendor = VendorPage(page).open().new()

    _expect_country_layout(vendor, settings.country, vendor.STATE, vendor.ZIP_CODE, vendor.BUSINESS_REG_NO)


@pytest.mark.br("BC-BR-430")
def test_purchase_request_new_fields_have_no_country_difference():
    # 8: TASK-MM-046 removes this skip when it adds the purchase request screen
    pytest.skip("No purchase request screen yet (TASK-MM-046)")


@pytest.mark.br("BC-BR-430")
def test_purchase_request_policies_are_optional_in_every_country():
    # 9: GET /api/bc/field-policies?screen=Mm.PurchaseRequest; TASK-MM-046 removes this skip with the screen
    pytest.skip("No purchase request screen yet (TASK-MM-046)")
