-- Demo data for the inventory statement report (--demo only). Fictional codes and names only.
-- ITEM_CLASS codes HARDWARE, CABLE and MATERIAL with their ko/en names, and a class on each demo item that has none yet, so the
-- report has class rows and its detail view has an item class to pick (MM-BR-657, MM-BR-658). A code or class already there is
-- kept as it is.
-- Three more movements of the demo bolt (0903) in 2026-11 on the default warehouse's Location '*' and Lot '*', all at 0.45 so the
-- moving average cost stays the purchase price: a delivery of 100 (DN), an unplanned receipt of 20 (UR) and a vendor return of
-- 10 (VR), so the report shows Sales and Other. The on-hand row and the item totals follow, like a posted movement (MM-BR-601).
-- It runs once: nothing is added when the movements are already there, a demo input is missing or the stock is short.
-- An applied script is not changed. More demo data goes into a new script.

INSERT INTO sys_code_minor (major_id, minor_code, sort_order, created_by, updated_by)
SELECT m.id, v.minor_code, v.sort_order, 'system', 'system'
FROM sys_code_major m CROSS JOIN (VALUES
    ('HARDWARE', 10),
    ('CABLE', 20),
    ('MATERIAL', 30)
) AS v (minor_code, sort_order)
WHERE m.major_code = 'ITEM_CLASS'
ON CONFLICT DO NOTHING;

INSERT INTO sys_code_minor_translation (minor_id, lang_code, name, created_by, updated_by)
SELECT n.id, v.lang_code, v.name, 'system', 'system'
FROM sys_code_minor n
JOIN sys_code_major m ON m.id = n.major_id
JOIN (VALUES
    ('HARDWARE', 'ko', '철물'),
    ('HARDWARE', 'en', 'Hardware'),
    ('CABLE', 'ko', '케이블'),
    ('CABLE', 'en', 'Cable'),
    ('MATERIAL', 'ko', '원자재'),
    ('MATERIAL', 'en', 'Material')
) AS v (minor_code, lang_code, name) ON v.minor_code = n.minor_code
WHERE m.major_code = 'ITEM_CLASS'
ON CONFLICT DO NOTHING;

UPDATE bc_item i
SET class = v.class, updated_at = now(), updated_by = 'system'
FROM (VALUES
    ('DEMO-BOLT-10', 'HARDWARE'),
    ('DEMO-PANEL-01', 'HARDWARE'),
    ('DEMO-CABLE-LOT', 'CABLE'),
    ('DEMO-KIT-01', 'CABLE'),
    ('DEMO-SET-01', 'CABLE'),
    ('DEMO-RESIN-LOT', 'MATERIAL'),
    ('DEMO-RESIN-LOC', 'MATERIAL')
) AS v (item_cd, class)
WHERE i.item_cd = v.item_cd AND i.class IS NULL;

DO $$
DECLARE
    v_bolt_id bigint;
    v_warehouse_id bigint;
    v_location_id bigint;
    v_lot_id bigint;
BEGIN
    SELECT id INTO v_bolt_id FROM bc_item WHERE item_cd = 'DEMO-BOLT-10';
    SELECT id INTO v_warehouse_id FROM bc_warehouse WHERE is_default;
    SELECT id INTO v_location_id FROM bc_location WHERE warehouse_id = v_warehouse_id AND location_code = '*';
    SELECT id INTO v_lot_id FROM mm_lot WHERE item_id = v_bolt_id AND lot_no = '*';
    IF v_bolt_id IS NULL OR v_warehouse_id IS NULL OR v_location_id IS NULL OR v_lot_id IS NULL
       OR EXISTS (SELECT 1 FROM mm_goods_movement WHERE document_no IN ('DEMO-IS-0001', 'DEMO-IS-0002', 'DEMO-IS-0003'))
       OR coalesce((SELECT onhand_qty FROM mm_onhand
                    WHERE item_id = v_bolt_id AND warehouse_id = v_warehouse_id AND location_id = v_location_id AND lot_id = v_lot_id), 0) < 100 THEN
        RETURN;
    END IF;

    INSERT INTO mm_goods_movement (document_no, document_dt, mov_type, item_id, warehouse_id, location_id, lot_id, qty, prc, amount,
                                   ref_key, ref_seq, created_by, updated_by)
    VALUES ('DEMO-IS-0001', DATE '2026-11-24', 'DN', v_bolt_id, v_warehouse_id, v_location_id, v_lot_id, -100, 0.45, -45.00,
            'DEMO-STATEMENT', 1, 'system', 'system'),
           ('DEMO-IS-0002', DATE '2026-11-25', 'UR', v_bolt_id, v_warehouse_id, v_location_id, v_lot_id, 20, 0.45, 9.00,
            'DEMO-STATEMENT', 2, 'system', 'system'),
           ('DEMO-IS-0003', DATE '2026-11-26', 'VR', v_bolt_id, v_warehouse_id, v_location_id, v_lot_id, -10, 0.45, -4.50,
            'DEMO-STATEMENT', 3, 'system', 'system');

    UPDATE mm_onhand
    SET onhand_qty = onhand_qty - 90, updated_at = now(), updated_by = 'system'
    WHERE item_id = v_bolt_id AND warehouse_id = v_warehouse_id AND location_id = v_location_id AND lot_id = v_lot_id;
    UPDATE bc_item i
    SET onhand_qty = coalesce(i.onhand_qty, 0) - 90,
        stk_val = coalesce(i.stk_val, 0) - 40.50,
        mvg_cost = (coalesce(i.stk_val, 0) - 40.50) / (coalesce(i.onhand_qty, 0) - 90),
        updated_by = 'system', updated_at = now()
    WHERE i.id = v_bolt_id;
END
$$;
