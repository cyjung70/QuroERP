-- Demo alternate item data for the alternate item screen (--demo only, TASK-BC-024). Fictional codes and names only.
-- The bolt is already in DEMO-FASTENER (0928), so searching that group shows it. This script adds the group DEMO-ALT-CABLE in the
-- demo item class CABLE (0924) and puts the demo cable reel (0908) in it: adding the reel to DEMO-FASTENER then asks to move it
-- from DEMO-ALT-CABLE (MM-BR-812). The reel is put in the group only when it is in no group yet.
-- The group belongs to the first company, as in 0928 and 0930; before a company is made it has no company yet, and the first
-- company takes it over (--set-country). The class and the reel are matched in that company (null-safe).
-- Fixed in place (approved exception): the first version left company_id out, which fails on a database that has a company
-- (company_id NOT NULL, Seed 0745). It had only been applied before a company was made, where both versions write the same rows.
-- An applied script is not changed otherwise. More demo groups go into a new script.
-- Exception (approved, TASK-CORE-095): ON CONFLICT (company_id, alt_item_group_cd), the key that stays after schema script 0429.

DO $$
DECLARE
    v_company bigint := (SELECT id FROM bc_company ORDER BY id LIMIT 1);
BEGIN
    INSERT INTO bc_alternate_item_group (company_id, alt_item_group_cd, alt_item_group_name, class, created_by, updated_by)
    SELECT v_company, 'DEMO-ALT-CABLE', 'Demo Cable Alternates', 'CABLE', 'system', 'system'
    WHERE EXISTS (
        SELECT 1 FROM sys_code_minor n JOIN sys_code_major m ON m.id = n.major_id
        WHERE m.major_code = 'ITEM_CLASS' AND n.minor_code = 'CABLE' AND n.company_id IS NOT DISTINCT FROM v_company)
    ON CONFLICT (company_id, alt_item_group_cd) DO NOTHING;

    UPDATE bc_item i
    SET alternate_item_group_id = g.id, updated_at = now(), updated_by = 'system'
    FROM bc_alternate_item_group g
    WHERE i.item_cd = 'DEMO-CABLE-LOT' AND i.alternate_item_group_id IS NULL
      AND g.alt_item_group_cd = 'DEMO-ALT-CABLE' AND g.company_id IS NOT DISTINCT FROM v_company
      AND i.company_id IS NOT DISTINCT FROM v_company;
END $$;
