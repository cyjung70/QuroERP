-- Multi-company 1 (TASK-CORE-083): company code and the company of an API key.
-- bc_company.company_code is the company key people type at login (BC-BR-301). Existing companies get MAIN.
-- sys_api_client.company_id: an API key belongs to one company (security.md). Existing keys get the existing company.
-- A database without a company row (country not set) has no row to fill, so the script does not fail there.
-- An applied script is not changed. Later changes go into a new script.

ALTER TABLE bc_company ADD COLUMN company_code varchar;
UPDATE bc_company SET company_code = 'MAIN';
ALTER TABLE bc_company ALTER COLUMN company_code SET NOT NULL;
ALTER TABLE bc_company ADD CONSTRAINT uq_bc_company_company_code UNIQUE (company_code);

ALTER TABLE sys_api_client ADD COLUMN company_id bigint;
UPDATE sys_api_client SET company_id = (SELECT min(id) FROM bc_company);
ALTER TABLE sys_api_client ALTER COLUMN company_id SET NOT NULL;
ALTER TABLE sys_api_client ADD CONSTRAINT fk_sys_api_client_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sys_api_client_company_id ON sys_api_client (company_id);
