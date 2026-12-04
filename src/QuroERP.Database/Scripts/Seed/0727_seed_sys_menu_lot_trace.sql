-- Screen menu for the Lot trace (MM-UC-040, app-shell.md 3.2), with Full Access for the admin role, as in 0708. The screen
-- only reads; a user needs the menu on a role to open it. A code already there is kept as it is; other roles are not assigned.
-- Exception (approved, TASK-CORE-093): ON CONFLICT (company_id, menu_code), the key that stays after schema script 0427 drops the one-column key (menu_code).

INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT 'G2MM07', 'Lot Trace', 'P', '/mm/lot-trace', 'mm', g.id, 'Y', 'system', 'system'
FROM sys_menu g
WHERE g.menu_code = 'G2MM'
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (role_id, menu_id, full_access, created_by, updated_by)
SELECT r.id, m.id, 'Y', 'system', 'system'
FROM sys_role r
JOIN sys_menu m ON m.menu_code = 'G2MM07'
WHERE r.role_code = 'admin'
  AND NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);
