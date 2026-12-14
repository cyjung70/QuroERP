-- Screen menus for the inventory month closing and its cancel, the paths that guard their API (TASK-MM-015, app-shell.md 3.2,
-- MM-BR-415), with Full Access for the admin role, as in 0788. Other roles are not assigned: a role gets the closing and the cancel
-- apart.
-- Each company gets the menus under its own group (G2MM) and its own admin role. A new installation has no company yet: its group
-- and role have none, and the rows written here have none either until the first company takes them over (--set-country).
-- A company that already has a menu for a screen path keeps it, and a code already used by another screen is never taken.
-- Running it again changes nothing.

INSERT INTO sys_menu (company_id, menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT g.company_id, x.menu_code, x.name, 'P', x.program_id, 'mm', g.id, 'Y', 'system', 'system'
FROM sys_menu g
CROSS JOIN (VALUES ('G2MM17', 'Inventory Closing', '/mm/inventory-closing'),
                   ('G2MM18', 'Inventory Closing Cancel', '/mm/inventory-closing-cancel')) AS x (menu_code, name, program_id)
WHERE g.menu_code = 'G2MM'
  AND NOT EXISTS (SELECT 1 FROM sys_menu m
                  WHERE m.company_id IS NOT DISTINCT FROM g.company_id AND m.program_id = x.program_id)
  AND NOT EXISTS (SELECT 1 FROM sys_menu m WHERE m.company_id IS NOT DISTINCT FROM g.company_id AND m.menu_code = x.menu_code)
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (company_id, role_id, menu_id, full_access, created_by, updated_by)
SELECT r.company_id, r.id, m.id, 'Y', 'system', 'system'
FROM sys_menu m
JOIN sys_role r ON r.company_id IS NOT DISTINCT FROM m.company_id AND r.role_code = 'admin'
WHERE m.program_id IN ('/mm/inventory-closing', '/mm/inventory-closing-cancel')
  AND NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);
