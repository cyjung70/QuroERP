-- Screen menu for the stock count (MM-UC-006, app-shell.md 3.2), with Full Access for the admin role, as in 0730. The stock
-- count API checks this path for changes (BC-BR-214). The menu is found by its screen path, so a database that has the path under
-- another code keeps it, and a code already used by another screen is never taken. Other roles are not assigned.
-- Exception (approved, TASK-CORE-093): ON CONFLICT (company_id, menu_code), the key that stays after schema script 0427 drops
-- the one-column key (menu_code).

INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT 'G2MM12', 'Stock Count', 'P', '/mm/stock-count', 'mm', g.id, 'Y', 'system', 'system'
FROM sys_menu g
WHERE g.menu_code = 'G2MM'
  AND NOT EXISTS (SELECT 1 FROM sys_menu x WHERE x.program_id = '/mm/stock-count')
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (role_id, menu_id, full_access, created_by, updated_by)
SELECT r.id, m.id, 'Y', 'system', 'system'
FROM sys_role r
JOIN sys_menu m ON m.program_id = '/mm/stock-count'
WHERE r.role_code = 'admin'
  AND NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);
