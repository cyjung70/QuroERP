-- Company date format and VAT included default, changed on the localization setting (TASK-BC-054)
-- Definition: docs/architecture/database-tables/BC.md (bc_company.date_format, tax_included_default), BC-BR-438, BC-BR-550
-- Applied scripts are never edited. Add a new numbered script for changes.

-- New documents default to VAT excluded (BC-BR-550); only a KR company can turn it on (BC-BR-549, checked by the Domain)
ALTER TABLE bc_company ADD COLUMN tax_included_default boolean NOT NULL DEFAULT false;

-- Existing companies get the country default (US MM/dd/yyyy, KR yyyy-MM-dd). New companies state it (ICountryProfile.DateFormat);
-- the column default keeps rows written without it at the US default, as 0103 did for the other country values of the legacy rows
ALTER TABLE bc_company ADD COLUMN date_format varchar;

UPDATE bc_company
   SET date_format = CASE country_code WHEN 'KR' THEN 'yyyy-MM-dd' ELSE 'MM/dd/yyyy' END
 WHERE date_format IS NULL;

ALTER TABLE bc_company ALTER COLUMN date_format SET DEFAULT 'MM/dd/yyyy';
ALTER TABLE bc_company ALTER COLUMN date_format SET NOT NULL;
ALTER TABLE bc_company ADD CONSTRAINT ck_bc_company_date_format CHECK (date_format IN ('yyyy-MM-dd', 'MM/dd/yyyy', 'dd/MM/yyyy'));
