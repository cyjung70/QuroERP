-- Screen menu for the AR receipt path that guards its API (TASK-SD-035, app-shell.md 3.2), with Full Access for the admin role,
-- as in 0710. Other roles are not assigned. The name shown is the resource of the code: G3SD06 PDA Issue, G3SD07 AR Receipt.
-- Earlier builds of unmerged branches seeded these paths under other codes in some databases, so the screens showed each
-- other's names. Under each sales group (one per company):
-- 1. AR Receipt on G3SD06 and PDA Issue on G3SD07 swap their codes.
-- 2. PDA Issue moves to G3SD06 and AR Receipt to G3SD07 when that code is free.
-- 3. AR Receipt is added as G3SD07 when the group has no menu for its path.
-- A row keeps its id, so role assignments follow it. Running it again changes nothing.
-- Exception (approved, TASK-CORE-093): ON CONFLICT (company_id, menu_code), the key that stays after schema script 0427 drops
-- the one-column key (menu_code).

UPDATE sys_menu a
SET menu_code = 'G3SD07-SWAP', updated_by = 'system', updated_at = now()
WHERE a.program_id = '/sd/ar-receipt' AND a.menu_code = 'G3SD06'
  AND EXISTS (SELECT 1 FROM sys_menu p
              WHERE p.parent_menu_id = a.parent_menu_id AND p.program_id = '/sd/pda-issue' AND p.menu_code = 'G3SD07');

UPDATE sys_menu p
SET menu_code = 'G3SD06', updated_by = 'system', updated_at = now()
WHERE p.program_id = '/sd/pda-issue' AND p.menu_code <> 'G3SD06'
  AND NOT EXISTS (SELECT 1 FROM sys_menu x WHERE x.parent_menu_id = p.parent_menu_id AND x.menu_code = 'G3SD06');

UPDATE sys_menu a
SET menu_code = 'G3SD07', updated_by = 'system', updated_at = now()
WHERE a.program_id = '/sd/ar-receipt' AND a.menu_code <> 'G3SD07'
  AND NOT EXISTS (SELECT 1 FROM sys_menu x WHERE x.parent_menu_id = a.parent_menu_id AND x.menu_code = 'G3SD07');

INSERT INTO sys_menu (menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT 'G3SD07', 'AR Receipt', 'P', '/sd/ar-receipt', 'sd', g.id, 'Y', 'system', 'system'
FROM sys_menu g
WHERE g.menu_code = 'G3SD'
  AND NOT EXISTS (SELECT 1 FROM sys_menu x WHERE x.parent_menu_id = g.id AND x.program_id = '/sd/ar-receipt')
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (role_id, menu_id, full_access, created_by, updated_by)
SELECT r.id, m.id, 'Y', 'system', 'system'
FROM sys_role r
JOIN sys_menu m ON m.program_id = '/sd/ar-receipt'
WHERE r.role_code = 'admin'
  AND NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);
