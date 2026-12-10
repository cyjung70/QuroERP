-- Repair for databases that applied an early build of TASK-MM-035, whose script 0744_seed_sys_menu_unplanned_receipt put the
-- unplanned receipt screen on G2MM12, the code of the stock count screen (0749). Where that build ran before the stock count
-- menu, the stock count got no menu: 0744_seed_sys_menu_stock_count and 0749 never take a code that is in use.
-- 1. In each company, an unplanned receipt menu on G2MM12 moves to G2MM13 (its code since 0751), unless G2MM13 is taken.
-- 2. Each company that has no stock count menu gets it on G2MM12 under its own group (G2MM), with Full Access for its admin
--    role, as 0749 does. A code already used by another screen is never taken.
-- Role menus point at the menu id, so they follow the moved menu. Running it again changes nothing. A database that never ran
-- the early build changes nothing.

-- 1. The unplanned receipt menu leaves the stock count code
UPDATE sys_menu m
SET menu_code = 'G2MM13', updated_at = now(), updated_by = 'system'
WHERE m.menu_code = 'G2MM12'
  AND m.program_id = '/mm/unplanned-receipt'
  AND NOT EXISTS (SELECT 1 FROM sys_menu x WHERE x.company_id IS NOT DISTINCT FROM m.company_id AND x.menu_code = 'G2MM13');

-- 2. The stock count menu for each company that lacks it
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
