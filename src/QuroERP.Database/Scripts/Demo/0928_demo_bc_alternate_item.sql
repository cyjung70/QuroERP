-- Demo alternate item groups for the alternate item screen (TASK-BC-024, --demo only). Fictional codes and names.
-- Two groups with one Inventory item each (MM-BR-811): searching DEMO-ALT-BOLT shows the bolt, and adding the cable reel to it
-- asks to move the reel from DEMO-ALT-CABLE (MM-BR-812). The classes are the demo ITEM_CLASS codes of 0924.
-- It runs once: an existing group is kept, and an item that already has a group keeps it.
-- An applied script is not changed. More demo groups go into a new script.

INSERT INTO bc_alternate_item_group (alt_item_group_cd, alt_item_group_name, class, created_by, updated_by)
SELECT v.cd, v.name, v.class, 'system', 'system'
FROM (VALUES ('DEMO-ALT-BOLT', 'Demo Bolt Alternates', 'HARDWARE'),
             ('DEMO-ALT-CABLE', 'Demo Cable Alternates', 'CABLE')) AS v (cd, name, class)
WHERE NOT EXISTS (SELECT 1 FROM bc_alternate_item_group g
                  WHERE g.alt_item_group_cd = v.cd AND g.company_id = sys_default_company_id());

UPDATE bc_item i
SET alternate_item_group_id = g.id, updated_at = now(), updated_by = 'system'
FROM (VALUES ('DEMO-BOLT-10', 'DEMO-ALT-BOLT'), ('DEMO-CABLE-LOT', 'DEMO-ALT-CABLE')) AS v (item_cd, group_cd)
JOIN bc_alternate_item_group g ON g.alt_item_group_cd = v.group_cd AND g.company_id = sys_default_company_id()
WHERE i.item_cd = v.item_cd
  AND i.company_id = g.company_id
  AND i.alternate_item_group_id IS NULL;
