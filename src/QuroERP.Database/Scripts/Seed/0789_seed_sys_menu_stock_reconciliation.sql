-- Screen menu for the stock reconciliation path that guards its API (TASK-MM-029, app-shell.md 3.2), with Full Access for the
-- admin role, as in 0735. Other roles are not assigned.
-- Code G2MM15, the next free code of the Purchasing & Inventory group (G2MM12 to G2MM14 are taken). The menu is found
-- by its screen path, so a database that has the path under another code keeps it, and a code already used by another
-- screen is never taken.
-- Company key (database.md "회사 키", after 0745): each company gets the menu under its own group and the role menu of its own
-- admin role, and every INSERT names the company. A new installation without a company gets the rows without one; the first
-- company takes them over (--set-country) and later companies copy them.
-- Exception (approved, TASK-CORE-093): ON CONFLICT (company_id, menu_code), the key that stays after schema script 0427 drops
-- the one-column key (menu_code).

INSERT INTO sys_menu (company_id, menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT g.company_id, 'G2MM15', 'Stock Reconciliation', 'P', '/mm/stock-reconciliation', 'mm', g.id, 'Y', 'system', 'system'
FROM sys_menu g
WHERE g.menu_code = 'G2MM'
  AND NOT EXISTS (
      SELECT 1 FROM sys_menu x
      WHERE x.company_id IS NOT DISTINCT FROM g.company_id AND x.program_id = '/mm/stock-reconciliation')
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (company_id, role_id, menu_id, full_access, created_by, updated_by)
SELECT r.company_id, r.id, m.id, 'Y', 'system', 'system'
FROM sys_role r
JOIN sys_menu m ON m.program_id = '/mm/stock-reconciliation' AND m.company_id IS NOT DISTINCT FROM r.company_id
WHERE r.role_code = 'admin'
  AND NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);
