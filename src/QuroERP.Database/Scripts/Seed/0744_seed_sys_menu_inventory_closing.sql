-- Screen menus for the inventory month closing and its cancel, the paths that guard their API (TASK-MM-015, app-shell.md 3.2,
-- MM-BR-415), with Full Access for the admin role, as in 0735. Other roles are not assigned: a role gets the closing and the cancel
-- apart. The menu is found by its screen path, so a database that has the path under another code keeps it.
-- Exception (approved, TASK-CORE-093): ON CONFLICT (company_id, menu_code), the key that stays after schema script 0427 drops
-- the one-column key (menu_code).

INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT x.menu_code, x.name, 'P', x.program_id, 'mm', g.id, 'Y', 'system', 'system'
FROM sys_menu g
CROSS JOIN (VALUES ('G2MM12', 'Inventory Closing', '/mm/inventory-closing'),
                   ('G2MM13', 'Inventory Closing Cancel', '/mm/inventory-closing-cancel')) AS x (menu_code, name, program_id)
WHERE g.menu_code = 'G2MM'
  AND NOT EXISTS (SELECT 1 FROM sys_menu m WHERE m.program_id = x.program_id)
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (role_id, menu_id, full_access, created_by, updated_by)
SELECT r.id, m.id, 'Y', 'system', 'system'
FROM sys_role r
JOIN sys_menu m ON m.program_id IN ('/mm/inventory-closing', '/mm/inventory-closing-cancel')
WHERE r.role_code = 'admin'
  AND NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);
