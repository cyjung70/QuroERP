-- Screen menus for the review grids of goods receipts and supplier invoices (TASK-CORE-120, review-grid.md 1, app-shell.md 3.2), with
-- Full Access for the admin role, as in 0805. The screens call the goods receipt and supplier invoice APIs, whose permission is the
-- document screen's (BC-BR-609); these menus open the screens. Other roles are not assigned. Codes G2MM22 and G2MM23, after G2MM21.
-- Each company gets the menus under its own group (G2MM) and its own admin role. A new installation has no company yet: its group
-- and role have none, and the rows written here have none either until the first company takes them over (--set-country).
-- A company that already has a menu for the screen path keeps it, and a code already used by another screen is never taken.
-- Running it again changes nothing.

INSERT INTO sys_menu (company_id, menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT g.company_id, v.menu_code, v.name, 'P', v.program_id, 'mm', g.id, 'Y', 'system', 'system'
FROM sys_menu g
CROSS JOIN (VALUES ('G2MM22', 'Goods Receipt Review', '/mm/goods-receipt-review'),
                   ('G2MM23', 'Supplier Invoice Review', '/mm/supplier-invoice-review')) AS v (menu_code, name, program_id)
WHERE g.menu_code = 'G2MM'
  AND NOT EXISTS (SELECT 1 FROM sys_menu x
                  WHERE x.company_id IS NOT DISTINCT FROM g.company_id AND x.program_id = v.program_id)
  AND NOT EXISTS (SELECT 1 FROM sys_menu x WHERE x.company_id IS NOT DISTINCT FROM g.company_id AND x.menu_code = v.menu_code)
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (company_id, role_id, menu_id, full_access, created_by, updated_by)
SELECT r.company_id, r.id, m.id, 'Y', 'system', 'system'
FROM sys_menu m
JOIN sys_role r ON r.company_id IS NOT DISTINCT FROM m.company_id AND r.role_code = 'admin'
WHERE m.program_id IN ('/mm/goods-receipt-review', '/mm/supplier-invoice-review')
  AND NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);
