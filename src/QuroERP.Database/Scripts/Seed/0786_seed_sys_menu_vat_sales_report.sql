-- Screen menu for the KR sales VAT report path that guards its API (TASK-SD-062, SD-UC-050, app-shell.md 3.2), with Full Access
-- for the admin role, as in 0783. Other roles are not assigned.
-- Code G4RP34: G4RP01 to G4RP33 are taken or kept by report menus of this and other tasks in progress, so this report takes a free
-- code after them.
-- company_id has no default since 0745 (TASK-CORE-104), so each company gets the menu under its own group (G4RP) and its own
-- admin role. A new installation has no company yet: its group and role have none, and the rows written here have none either
-- until the first company takes them over (--set-country).
-- A company that already has a menu for the screen path keeps it, and a code already used by another screen is never taken.
-- Running it again changes nothing.

INSERT INTO sys_menu (company_id, menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT g.company_id, 'G4RP34', 'Sales VAT Summary', 'P', '/sd/report-vat-sales', 'sd', g.id, 'Y', 'system', 'system'
FROM sys_menu g
WHERE g.menu_code = 'G4RP'
  AND NOT EXISTS (SELECT 1 FROM sys_menu x
                  WHERE x.company_id IS NOT DISTINCT FROM g.company_id AND x.program_id = '/sd/report-vat-sales')
  AND NOT EXISTS (SELECT 1 FROM sys_menu x WHERE x.company_id IS NOT DISTINCT FROM g.company_id AND x.menu_code = 'G4RP34')
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (company_id, role_id, menu_id, full_access, created_by, updated_by)
SELECT r.company_id, r.id, m.id, 'Y', 'system', 'system'
FROM sys_menu m
JOIN sys_role r ON r.company_id IS NOT DISTINCT FROM m.company_id AND r.role_code = 'admin'
WHERE m.program_id = '/sd/report-vat-sales'
  AND NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);
