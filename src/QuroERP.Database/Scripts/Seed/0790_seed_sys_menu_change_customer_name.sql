-- Screen menu for the customer name change (TASK-BC-031, BC-UC-016, app-shell.md 3.2), with Full Access for the admin role, as in 0788.
-- The customer name change API checks this path: the preview needs the menu, the change needs Full Access (SD-BR-313, BC-BR-214).
-- Other roles are not assigned. Code G1BA13: G1BA12 is the location menu, the last code in the master data group.
-- Each company gets the menu under its own group (G1BA) and its own admin role. A new installation has no company yet: its group
-- and role have none, and the rows written here have none either until the first company takes them over (--set-country).
-- A company that already has a menu for the screen path keeps it, and a code already used by another screen is never taken.
-- Running it again changes nothing.

INSERT INTO sys_menu (company_id, menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT g.company_id, 'G1BA13', 'Change Customer Name', 'P', '/bc/change-customer-name', 'bc', g.id, 'Y', 'system', 'system'
FROM sys_menu g
WHERE g.menu_code = 'G1BA'
  AND NOT EXISTS (SELECT 1 FROM sys_menu x
                  WHERE x.company_id IS NOT DISTINCT FROM g.company_id AND x.program_id = '/bc/change-customer-name')
  AND NOT EXISTS (SELECT 1 FROM sys_menu x WHERE x.company_id IS NOT DISTINCT FROM g.company_id AND x.menu_code = 'G1BA13')
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (company_id, role_id, menu_id, full_access, created_by, updated_by)
SELECT r.company_id, r.id, m.id, 'Y', 'system', 'system'
FROM sys_menu m
JOIN sys_role r ON r.company_id IS NOT DISTINCT FROM m.company_id AND r.role_code = 'admin'
WHERE m.program_id = '/bc/change-customer-name'
  AND NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);
