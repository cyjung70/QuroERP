-- Business places, field policies, module decimals, tax areas and tax codes per company (TASK-CORE-094, database.md "회사 키",
-- tax.md, localization.md). 0424 added (company_id, ...) keys next to the old one-column keys, so a second company could not
-- use a code the first company has, nor have a default business place of its own. This script drops the one-column keys; only
-- the company keys remain. As in 0425 to 0427, they count NULL companies as equal, so rows written before the first company
-- exists (Schema and Seed of a new installation) cannot be duplicated either.
-- Tax area rates (tax_area_id, effective_from) keep their key: the tax area sets the company.

ALTER TABLE bc_business_place DROP CONSTRAINT uq_bc_business_place_business_place_code;
ALTER TABLE bc_business_place DROP CONSTRAINT uq_bc_business_place_company_id_business_place_code;
ALTER TABLE bc_business_place ADD CONSTRAINT uq_bc_business_place_company_id_business_place_code
    UNIQUE NULLS NOT DISTINCT (company_id, business_place_code);

-- One default business place per company (BC-BR-319)
DROP INDEX uq_bc_business_place_single_default;
DROP INDEX ux_bc_business_place_company_id_is_default;
CREATE UNIQUE INDEX ux_bc_business_place_company_id_is_default ON bc_business_place (company_id, is_default) NULLS NOT DISTINCT
    WHERE is_default;

ALTER TABLE bc_field_policy DROP CONSTRAINT uq_bc_field_policy_field_key;
ALTER TABLE bc_field_policy DROP CONSTRAINT uq_bc_field_policy_company_id_field_key;
ALTER TABLE bc_field_policy ADD CONSTRAINT uq_bc_field_policy_company_id_field_key UNIQUE NULLS NOT DISTINCT (company_id, field_key);

ALTER TABLE sys_decimal_setting DROP CONSTRAINT uq_sys_decimal_setting_module;
ALTER TABLE sys_decimal_setting DROP CONSTRAINT uq_sys_decimal_setting_company_id_module;
ALTER TABLE sys_decimal_setting ADD CONSTRAINT uq_sys_decimal_setting_company_id_module UNIQUE NULLS NOT DISTINCT (company_id, module);

ALTER TABLE bc_tax_area DROP CONSTRAINT uq_bc_tax_area_tax_area_code;
ALTER TABLE bc_tax_area DROP CONSTRAINT uq_bc_tax_area_company_id_tax_area_code;
ALTER TABLE bc_tax_area ADD CONSTRAINT uq_bc_tax_area_company_id_tax_area_code UNIQUE NULLS NOT DISTINCT (company_id, tax_area_code);

ALTER TABLE bc_tax_code DROP CONSTRAINT uq_bc_tax_code_tax_code;
ALTER TABLE bc_tax_code DROP CONSTRAINT uq_bc_tax_code_company_id_tax_code;
ALTER TABLE bc_tax_code ADD CONSTRAINT uq_bc_tax_code_company_id_tax_code UNIQUE NULLS NOT DISTINCT (company_id, tax_code);
