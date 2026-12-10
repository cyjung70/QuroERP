-- Demo alternate item groups for the alternate item group screen (--demo only, TASK-BC-038). Fictional names only.
-- Two groups in the demo item class HARDWARE (0924): DEMO-FASTENER holds the demo bolt (0903), so deleting it shows MM-E-814
-- (MM-BR-814); DEMO-SPARE has no items and can be deleted. The bolt is put in the group only when it is in no group yet.
-- The company match is null-safe: before a company is made the demo rows have no company yet.
-- An applied script is not changed. More demo groups go into a new script.
-- Exception (approved, TASK-CORE-095): ON CONFLICT (company_id, alt_item_group_cd), the key that stays after schema script 0429.

INSERT INTO bc_alternate_item_group (alt_item_group_cd, alt_item_group_name, class, created_by, updated_by)
SELECT v.alt_item_group_cd, v.alt_item_group_name, 'HARDWARE', 'system', 'system'
FROM (VALUES
    ('DEMO-FASTENER', 'Demo Fasteners'),
    ('DEMO-SPARE', 'Demo Spare Parts')
) AS v (alt_item_group_cd, alt_item_group_name)
WHERE EXISTS (
    SELECT 1 FROM sys_code_minor n JOIN sys_code_major m ON m.id = n.major_id
    WHERE m.major_code = 'ITEM_CLASS' AND n.minor_code = 'HARDWARE')
ON CONFLICT (company_id, alt_item_group_cd) DO NOTHING;

UPDATE bc_item i
SET alternate_item_group_id = g.id, updated_at = now(), updated_by = 'system'
FROM bc_alternate_item_group g
WHERE i.item_cd = 'DEMO-BOLT-10' AND i.alternate_item_group_id IS NULL
  AND g.alt_item_group_cd = 'DEMO-FASTENER' AND g.company_id IS NOT DISTINCT FROM i.company_id;
