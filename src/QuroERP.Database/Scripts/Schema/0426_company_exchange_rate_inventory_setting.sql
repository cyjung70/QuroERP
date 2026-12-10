-- Exchange rates and the inventory setting per company (TASK-CORE-091, SD-BR-906, MM-BR-003, database.md "회사 키").
-- bc_exchange_rate: 0424 added (company_id, rate_dt, currency_code) next to the old (rate_dt, currency_code) key. The old key
-- stops two companies from keeping a rate for the same date and currency, and the new key was checked at once, so a save that
-- swaps the dates of two rates failed. One key is left: per company, checked at commit like the old key (0403).
-- mm_inventory_setting: one row per company instead of one row in the database.
-- Both keys count NULL companies as equal (as 0425), so a database before its first company keeps one rate per date and
-- currency and one setting row.

ALTER TABLE bc_exchange_rate DROP CONSTRAINT uq_bc_exchange_rate_rate_dt_currency_code;
ALTER TABLE bc_exchange_rate DROP CONSTRAINT uq_bc_exchange_rate_company_id_rate_dt_currency_code;
ALTER TABLE bc_exchange_rate
    ADD CONSTRAINT uq_bc_exchange_rate_company_id_rate_dt_currency_code UNIQUE NULLS NOT DISTINCT (company_id, rate_dt, currency_code)
        DEFERRABLE INITIALLY DEFERRED;

DROP INDEX uq_mm_inventory_setting_single_row;
ALTER TABLE mm_inventory_setting
    ADD CONSTRAINT uq_mm_inventory_setting_company_id UNIQUE NULLS NOT DISTINCT (company_id);
