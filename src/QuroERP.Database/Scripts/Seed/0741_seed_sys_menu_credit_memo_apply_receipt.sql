-- Screen menu for the Credit Memo apply (receipt) path that guards its API (TASK-SD-039, app-shell.md 3.2), with Full Access for the admin
-- role, as in 0740. A menu already there for the path is kept; other roles are not assigned. The name shown is the resource of the
-- code (Menu.G3SD10). Seed scripts also run on databases from before the company key (schema 0424), so they name no company column.
-- Exception (approved, TASK-CORE-093): ON CONFLICT (company_id, menu_code), the key that stays after schema script 0427 drops the
-- one-column key (menu_code).

INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT 'G3SD10', 'Credit Memo Apply (Receipt)', 'P', '/sd/credit-memo-apply-receipt', 'sd', g.id, 'Y', 'system', 'system'
FROM sys_menu g
WHERE g.menu_code = 'G3SD'
  AND NOT EXISTS (SELECT 1 FROM sys_menu x WHERE x.parent_menu_id = g.id AND x.program_id = '/sd/credit-memo-apply-receipt')
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (role_id, menu_id, full_access, created_by, updated_by)
SELECT r.id, m.id, 'Y', 'system', 'system'
FROM sys_role r
JOIN sys_menu m ON m.menu_code = 'G3SD10' AND m.program_id = '/sd/credit-memo-apply-receipt'
WHERE r.role_code = 'admin'
  AND NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);
