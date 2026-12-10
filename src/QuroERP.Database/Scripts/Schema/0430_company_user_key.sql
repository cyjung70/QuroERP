-- Users per company (TASK-CORE-092, BC-BR-017, BC-BR-121, docs/architecture/login.md, database.md "회사 키"). 0424 added the
-- (company_id, userid) key next to the old one-column key, so a second company could not have a user ID the first company has.
-- This script drops the one-column key; only the company key remains. As in 0425 to 0429, it counts NULL companies as equal, so
-- an account made before the first company exists cannot be duplicated either.
-- Auto-login tokens, login history and password history keep their columns: the user sets the company.

ALTER TABLE sys_app_user DROP CONSTRAINT uq_sys_app_user_userid;
ALTER TABLE sys_app_user DROP CONSTRAINT uq_sys_app_user_company_id_userid;
ALTER TABLE sys_app_user ADD CONSTRAINT uq_sys_app_user_company_id_userid UNIQUE NULLS NOT DISTINCT (company_id, userid);
