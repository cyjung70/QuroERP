-- Menu, role and Major codes per company (TASK-CORE-093, BC-BR-201, codes.md, database.md "회사 키").
-- 0424 added (company_id, code) keys next to the old one-column keys, so a second company could not use a code the first
-- company has. This script drops the one-column keys; only the company keys remain. As in 0425, they count NULL companies as
-- equal, so rows written before the first company exists (Seed of a new installation) cannot be duplicated either: the menu
-- Seed and Demo scripts write with ON CONFLICT (company_id, menu_code).
-- Minor codes (major_id, minor_code) and role menus (role_id, menu_id) keep their keys: the parent row sets the company.

ALTER TABLE sys_code_major DROP CONSTRAINT uq_sys_code_major_major_code;
ALTER TABLE sys_code_major DROP CONSTRAINT uq_sys_code_major_company_id_major_code;
ALTER TABLE sys_code_major ADD CONSTRAINT uq_sys_code_major_company_id_major_code UNIQUE NULLS NOT DISTINCT (company_id, major_code);

ALTER TABLE sys_menu DROP CONSTRAINT uq_sys_menu_menu_code;
ALTER TABLE sys_menu DROP CONSTRAINT uq_sys_menu_company_id_menu_code;
ALTER TABLE sys_menu ADD CONSTRAINT uq_sys_menu_company_id_menu_code UNIQUE NULLS NOT DISTINCT (company_id, menu_code);

ALTER TABLE sys_role DROP CONSTRAINT uq_sys_role_role_code;
ALTER TABLE sys_role DROP CONSTRAINT uq_sys_role_company_id_role_code;
ALTER TABLE sys_role ADD CONSTRAINT uq_sys_role_company_id_role_code UNIQUE NULLS NOT DISTINCT (company_id, role_code);
