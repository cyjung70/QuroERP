"""MG-TS-002: code conversion — Major and Minor codes, their en names, and the codes moved to setting tables.

Read only: db fixture SELECT and one GET. Runs only on the migration test DB (`-m migration`), never in CI.
"""

from __future__ import annotations

from decimal import Decimal

import pytest

from quro_tester.data import expect
from quro_tester.migration import MAJOR_MINOR_COUNTS, ROLE_CODES, SEED_USER, rows, scalar

CODE_MAJORS = "/api/sys/code-majors"
MIGRATION_LANG = "en"

UI_SETTINGS = {
    "customerbalance": 3000,
    "customercenter": 200,
    "customerlist": 200,
    "customerstatement": 3000,
    "itemlist": 400,
    "itemp": 100,
}

# Discount rates are negative percentages
DISCOUNT_RATES = {
    "D05": Decimal(-5),
    "D10": Decimal(-10),
    "D12": Decimal(-12),
    "D15": Decimal(-15),
    "D17": Decimal(-17),
    "D20": Decimal(-20),
    "D22": Decimal(-22),
    "D25": Decimal(-25),
    "D30": Decimal(-30),
    "D33": Decimal(-33),
    "D35": Decimal(-35),
    "D37": Decimal(-37),
}
DISCOUNT_RATE_SUM = Decimal(-261)

MINOR_COUNTS_SQL = """
SELECT m.major_code, count(n.id) AS minors
FROM sys_code_major m
LEFT JOIN sys_code_minor n ON n.major_id = m.id
WHERE m.major_code = ANY(%s)
GROUP BY m.major_code
"""

# Majors that did not come from the Seed (created by SEED_USER) are migrated ones
MIGRATED_MAJORS_SQL = "SELECT major_code FROM sys_code_major WHERE created_by <> %s"

# Translations of the migrated codes: language and count per table
MAJOR_TRANSLATIONS_SQL = """
SELECT t.lang_code, count(*) AS n
FROM sys_code_major_translation t
JOIN sys_code_major m ON m.id = t.major_id
WHERE m.major_code = ANY(%s) AND t.lang_code = %s
GROUP BY t.lang_code
"""
MINOR_TRANSLATIONS_SQL = """
SELECT t.lang_code, count(*) AS n
FROM sys_code_minor_translation t
JOIN sys_code_minor n ON n.id = t.minor_id
JOIN sys_code_major m ON m.id = n.major_id
WHERE m.major_code = ANY(%s) AND t.lang_code = %s
GROUP BY t.lang_code
"""
MIGRATED_TRANSLATION_LANGS_SQL = """
SELECT lang_code FROM sys_code_major_translation WHERE created_by <> %s
UNION
SELECT lang_code FROM sys_code_minor_translation WHERE created_by <> %s
"""

UNTRIMMED_NAMES_SQL = """
SELECT (SELECT count(*) FROM sys_code_major_translation WHERE name <> btrim(name) OR name = '')
     + (SELECT count(*) FROM sys_code_minor_translation WHERE name <> btrim(name) OR name = '')
"""


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-002")
@pytest.mark.br("BC-BR-404")
def test_migrated_major_codes_have_expected_minor_counts(db):
    # 1. 23 Majors with their Minor counts (232 in all); no other migrated Major
    majors = list(MAJOR_MINOR_COUNTS)
    found = {r["major_code"]: r["minors"] for r in rows(db, MINOR_COUNTS_SQL, majors)}
    assert found == MAJOR_MINOR_COUNTS
    assert sum(found.values()) == 232

    others = {r["major_code"] for r in rows(db, MIGRATED_MAJORS_SQL, SEED_USER)} - set(majors)
    assert not others, f"Migrated Majors outside the scenario list: {sorted(others)}"


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-002")
@pytest.mark.br("BC-BR-404")
def test_migrated_code_translations_are_en_one_per_code(db):
    # 2. Only en, one row per code: 23 Major names, 232 Minor names
    majors = list(MAJOR_MINOR_COUNTS)
    assert rows(db, MAJOR_TRANSLATIONS_SQL, majors, MIGRATION_LANG) == [{"lang_code": MIGRATION_LANG, "n": 23}]
    assert rows(db, MINOR_TRANSLATIONS_SQL, majors, MIGRATION_LANG) == [{"lang_code": MIGRATION_LANG, "n": 232}]
    langs = {r["lang_code"] for r in rows(db, MIGRATED_TRANSLATION_LANGS_SQL, SEED_USER, SEED_USER)}
    assert langs <= {MIGRATION_LANG}, f"Migrated translations in other languages: {sorted(langs)}"


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-002")
@pytest.mark.br("BC-BR-404")
def test_code_translation_names_trimmed_and_not_blank(db):
    # 3
    assert scalar(db, UNTRIMMED_NAMES_SQL) == 0


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-002")
@pytest.mark.br("BC-BR-404")
def test_roles_moved_out_of_codes(db):
    # 4
    assert {r["role_code"] for r in rows(db, "SELECT role_code FROM sys_role")} == ROLE_CODES


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-002")
@pytest.mark.br("BC-BR-404")
def test_screen_row_counts_moved_to_ui_setting(db):
    # 5
    found = {
        r["screen_code"]: r["default_rows"] for r in rows(db, "SELECT screen_code, default_rows FROM sys_ui_setting")
    }
    assert found == UI_SETTINGS


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-002")
@pytest.mark.br("SD-BR-404")
def test_discount_codes_moved_to_discount_rate_negative_percent(db):
    # 6
    found = {r["discount_code"]: r["rate"] for r in rows(db, "SELECT discount_code, rate FROM sd_discount_rate")}
    assert found == DISCOUNT_RATES
    assert sum(found.values()) == DISCOUNT_RATE_SUM


@pytest.mark.migration
@pytest.mark.country("US")
@pytest.mark.ts("MG-TS-002")
@pytest.mark.br("BC-BR-404")
def test_code_majors_api_lists_migrated_majors_with_names(api):
    # 7. Default language en: every migrated Major is there with a name
    found = {m["majorCode"]: m["name"] for m in expect(api.get(CODE_MAJORS), 200)}
    missing = set(MAJOR_MINOR_COUNTS) - set(found)
    assert not missing, f"{CODE_MAJORS}: Majors missing: {sorted(missing)}"
    blank = [code for code in MAJOR_MINOR_COUNTS if not (found[code] or "").strip()]
    assert not blank, f"{CODE_MAJORS}: Majors without a name: {blank}"
