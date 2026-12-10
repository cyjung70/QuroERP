-- Demo data again after the company key (TASK-CORE-087, --demo only).
-- 0424_company_key recreated the business tables, so a database whose demo scripts were already applied lost the demo data.
-- When that happened (the demo vendor of 0901 is gone), the journal rows of 0901-0921 are removed. The migrator then runs the
-- Demo scripts a second time in the same run, and those scripts put the data back with the company (column default).
-- On a database where the demo data is there (a new --demo installation), this script changes nothing.
-- 0900 adds menus, which 0424 kept, so it stays applied.
-- An applied script is not changed. Later changes go into a new script.

DELETE FROM schemaversions_demo
WHERE scriptname >= 'QuroERP.Database.Scripts.Demo.0901'
  AND scriptname < 'QuroERP.Database.Scripts.Demo.0922'
  AND NOT EXISTS (SELECT 1 FROM bc_vendor WHERE v_name = 'MAPLE LEAF SUPPLY');
