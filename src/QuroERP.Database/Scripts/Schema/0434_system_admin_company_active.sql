-- System admin and company in use (TASK-CORE-103, BC-BR-322, BC-BR-323). Work that spans every company (the shared security
-- settings, deactivating a company) is the system admin's. A company not in use keeps its data, but nobody can sign in to it.
-- No screen or API changes the flag in this release (BC-BR-322)
ALTER TABLE sys_app_user ADD COLUMN is_system_admin boolean NOT NULL DEFAULT false;
ALTER TABLE bc_company ADD COLUMN use_yn boolean NOT NULL DEFAULT true;

-- An existing installation: the admin user with the smallest id in the company with the smallest id. The install command marks the
-- first company's first admin of a new installation
UPDATE sys_app_user
SET is_system_admin = true
WHERE id = (SELECT u.id
            FROM sys_app_user u
            JOIN sys_role r ON r.id = u.role_id AND r.company_id = u.company_id
            WHERE r.role_code = 'admin' AND u.company_id = (SELECT min(id) FROM bc_company)
            ORDER BY u.id
            LIMIT 1);
