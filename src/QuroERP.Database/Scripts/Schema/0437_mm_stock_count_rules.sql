-- Stock count rules (TASK-MM-011, MM-UC-006). No screen or API wrote these tables before, and 0424 created them empty, so the
-- NOT NULL columns need no backfill.
--   mm_stock_count.ct_dt: the count date drives the book qty and the movement date (MM-BR-302, MM-BR-303)
--   mm_stock_count_line: every line names an item and a count qty (MM-BR-305, MM-BR-306)
--   uq_mm_stock_count_line_key: one line per item + Location + Lot in a count (MM-BR-358)
ALTER TABLE mm_stock_count ALTER COLUMN ct_dt SET NOT NULL;

ALTER TABLE mm_stock_count_line
    ALTER COLUMN item_id SET NOT NULL,
    ALTER COLUMN lot_id SET NOT NULL,
    ALTER COLUMN new_qty SET NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS uq_mm_stock_count_line_key
    ON mm_stock_count_line (stock_count_id, item_id, location_id, lot_id);
