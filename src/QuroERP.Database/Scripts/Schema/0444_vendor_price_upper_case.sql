-- Vendor price groups are stored trimmed and in upper case, so the purchase price table finds a vendor's price group
-- (MM-BR-854, MM-BR-901, TASK-BC-030). Existing vendor and purchase price rows are aligned here. Where two price rows of one
-- item become the same group, the row that was already trimmed and upper case stays; when none was, the most recently
-- updated row stays.
-- An applied script is not changed. Later changes go into a new script.

DELETE FROM bc_purchase_price p
USING (
    SELECT id,
           row_number() OVER (
               PARTITION BY upper(btrim(vendor_price)), item_id
               ORDER BY (vendor_price = upper(btrim(vendor_price))) DESC, updated_at DESC, id DESC) AS keep_order
    FROM bc_purchase_price
) r
WHERE p.id = r.id
  AND r.keep_order > 1;

UPDATE bc_purchase_price SET vendor_price = upper(btrim(vendor_price)) WHERE vendor_price <> upper(btrim(vendor_price));

UPDATE bc_vendor SET vendor_price = upper(btrim(vendor_price)) WHERE vendor_price <> upper(btrim(vendor_price));
