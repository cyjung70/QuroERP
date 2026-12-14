-- Demo reorder points for the purchase simulation screen (--demo only, TASK-MM-004). Fictional codes and names only.
-- The screen lists only items with a reorder point above 0 that are not Service, Kit or Set (MM-BR-501), and no demo item had
-- one. This script gives four demo inventory items a reorder point, so a search shows rows; with the item classes of 0924,
-- searching HARDWARE, CABLE or MATERIAL shows some of them. As installed, before the demo orders are received or shipped:
--   DEMO-BOLT-10 (HARDWARE)   ROP 2000: on hand 1060 + open PO 500 (0919) - open SO 20 (0920) = 1540, recommends 460
--   DEMO-CABLE-LOT (CABLE)    ROP 40:   on hand 50 (0908) - open SO 25 (0920) = 25, recommends 15
--   DEMO-PANEL-01 (HARDWARE)  ROP 10:   on hand 42, recommends 0
--   DEMO-RESIN-LOC (MATERIAL) ROP 50:   open PO 100 (0919), recommends 0
-- The demo invoices are of the freight service only (0910, 0925~0927), so the sales columns (M-2, M-1, M-0) show 0.
-- A reorder point already above 0 is kept. Running it again changes nothing. Every company's demo items get the same values.
-- An applied script is not changed. More demo data goes into a new script.

UPDATE bc_item i
SET reorder_point = v.reorder_point, updated_at = now(), updated_by = 'system'
FROM (VALUES
    ('DEMO-BOLT-10', 2000::numeric),
    ('DEMO-CABLE-LOT', 40::numeric),
    ('DEMO-PANEL-01', 10::numeric),
    ('DEMO-RESIN-LOC', 50::numeric)
) AS v (item_cd, reorder_point)
WHERE i.item_cd = v.item_cd AND coalesce(i.reorder_point, 0) = 0;
