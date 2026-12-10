-- Screen menu for the stock count (TASK-MM-011, MM-UC-006, app-shell.md 3.2), with Full Access for the admin role, as in 0730.
-- The stock count API checks this path for changes (BC-BR-214). Other roles are not assigned.
-- It takes the place of 0744_seed_sys_menu_stock_count, which was written before 0745 and named no company: that script is now
-- a no-op. A database that applied the old script keeps its rows, and every other company gets the menu here.
-- company_id has no default since 0745 (TASK-CORE-104), so each company gets the menu under its own group (G2MM) and its own
-- admin role, as 0744_seed_company_menu_code_all_companies does. A new installation has no company yet: its group and role have
-- none, and the rows written here have none either until the first company takes them over (--set-country).
-- A company that already has a menu for the screen path keeps it, and a code already used by another screen is never taken.
-- Running it again changes nothing.

INSERT INTO sys_menu (company_id, menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT g.company_id, 'G2MM12', 'Stock Count', 'P', '/mm/stock-count', 'mm', g.id, 'Y', 'system', 'system'
FROM sys_menu g
WHERE g.menu_code = 'G2MM'
  AND NOT EXISTS (SELECT 1 FROM sys_menu x
                  WHERE x.company_id IS NOT DISTINCT FROM g.company_id AND x.program_id = '/mm/stock-count')
  AND NOT EXISTS (SELECT 1 FROM sys_menu x WHERE x.company_id IS NOT DISTINCT FROM g.company_id AND x.menu_code = 'G2MM12')
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (company_id, role_id, menu_id, full_access, created_by, updated_by)
SELECT r.company_id, r.id, m.id, 'Y', 'system', 'system'
FROM sys_menu m
JOIN sys_role r ON r.company_id IS NOT DISTINCT FROM m.company_id AND r.role_code = 'admin'
WHERE m.program_id = '/mm/stock-count'
  AND NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);
