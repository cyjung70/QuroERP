-- Demo AP payment for the payment screen (--demo only). Fictional names and numbers only.
-- One more goods receipt of the demo vendor MAPLE LEAF SUPPLY (0901) dated 2026-11-12 with 50 demo bolts (0903), and one open
-- supplier invoice dated 2026-11-14 that matches it in full. One payment dated 2026-11-20 pays 10.00 of that invoice by wire
-- transfer, so it is partly paid (PA) with a balance of 12.50 (MM-BR-955, MM-BR-761). The open invoice of 0913 is left as it
-- is, so "Import Invoices" offers both invoices on a new payment (MM-BR-961). Everything is in the base currency (USD when no
-- company is set up yet) with tax code NONE, so the rate is 1 and there is no exchange difference (MM-BR-965).
-- The receipt posts its stock like a saved receipt (movement GR, on-hand rows, item totals and moving average cost,
-- MM-BR-111, MM-BR-601) on the default warehouse's Location '*' and the item's Lot '*' (MM-BR-713, MM-BR-363), and the GR, VI
-- and CP numbers come from the same counters the API uses (MM-BR-106, MM-BR-752, MM-BR-951).
-- It runs once: nothing is added when the demo payment or receipt is already there or a demo input is missing.
-- An applied script is not changed. More demo data goes into a new script.
-- The counter is written with ON CONFLICT (company_id, trans_type, period), like 0913 (approved exception, TASK-CORE-089).

DO $$
DECLARE
    v_vendor_id bigint;
    v_place_id bigint;
    v_warehouse_id bigint;
    v_location_id bigint;
    v_tax_id bigint;
    v_currency varchar;
    v_bolt_id bigint;
    v_bolt_lot_id bigint;
    v_last varchar;
    v_gr_no varchar;
    v_vi_no varchar;
    v_cp_no varchar;
    v_gr_id bigint;
    v_gr_line_id bigint;
    v_invoice_id bigint;
    v_payment_id bigint;
BEGIN
    SELECT id INTO v_vendor_id FROM bc_vendor WHERE v_name = 'MAPLE LEAF SUPPLY';
    SELECT id INTO v_place_id FROM bc_business_place WHERE is_default;
    SELECT id INTO v_warehouse_id FROM bc_warehouse WHERE is_default;
    SELECT id INTO v_location_id FROM bc_location WHERE warehouse_id = v_warehouse_id AND location_code = '*';
    SELECT id INTO v_tax_id FROM bc_tax_code WHERE tax_code = 'NONE';
    -- The company row comes with --set-country; without it the base currency is USD (like 0303)
    v_currency := coalesce((SELECT base_currency_code FROM bc_company ORDER BY id LIMIT 1), 'USD');
    SELECT id INTO v_bolt_id FROM bc_item WHERE item_cd = 'DEMO-BOLT-10';
    SELECT id INTO v_bolt_lot_id FROM mm_lot WHERE item_id = v_bolt_id AND lot_no = '*';
    IF v_vendor_id IS NULL OR v_place_id IS NULL OR v_warehouse_id IS NULL OR v_location_id IS NULL OR v_tax_id IS NULL
       OR v_bolt_id IS NULL OR v_bolt_lot_id IS NULL
       OR EXISTS (SELECT 1 FROM mm_ap_payment WHERE vendor_id = v_vendor_id AND ref_no = 'DEMO-PAY-2611')
       OR EXISTS (SELECT 1 FROM mm_goods_receipt WHERE vendor_id = v_vendor_id AND ref_no = 'DEMO-PL-2611B') THEN
        RETURN;
    END IF;

    -- The next receipt number of 2026-11: GR + yymm + 6 digits after the counter's last number
    SELECT trans_no INTO v_last FROM sys_document_number WHERE trans_type = 'GR' AND period = '2611' FOR UPDATE;
    v_gr_no := 'GR2611' || lpad((coalesce(substr(v_last, 7)::bigint, 0) + 1)::text, 6, '0');
    INSERT INTO sys_document_number (trans_type, period, trans_no, created_by, updated_by)
    VALUES ('GR', '2611', v_gr_no, 'system', 'system')
    ON CONFLICT (company_id, trans_type, period) DO UPDATE SET trans_no = excluded.trans_no, updated_at = now(), updated_by = 'system';

    INSERT INTO mm_goods_receipt (gr_no, type, vendor_id, gr_dt, warehouse_id, ref_no, remarks, currency_code, exchange_rate,
                                  supply_amt, tax_amt, tot_gr_amt, tot_base_amt, business_place_id, created_by, updated_by)
    VALUES (v_gr_no, 'ITEM', v_vendor_id, DATE '2026-11-12', v_warehouse_id, 'DEMO-PL-2611B', 'Demo receipt for the payment',
            v_currency, 1, 22.50, 0, 22.50, 22.50, v_place_id, 'system', 'system')
    RETURNING id INTO v_gr_id;

    -- 50 bolts at 0.45, invoiced in full below
    INSERT INTO mm_goods_receipt_line (goods_receipt_id, seq, item_id, item_name, warehouse_id, location_id, lot_id, gr_qty, gr_prc,
                                       gr_amt, tax_code_id, supply_amt, tax_amt, deductible, invoiced_qty, created_by, updated_by)
    VALUES (v_gr_id, 1, v_bolt_id, 'Demo Hex Bolt M10', v_warehouse_id, v_location_id, v_bolt_lot_id, 50, 0.45, 22.50, v_tax_id,
            22.50, 0, true, 50, 'system', 'system')
    RETURNING id INTO v_gr_line_id;

    -- The receipt's stock: one GR movement, the on-hand row and the item totals and moving average cost
    INSERT INTO mm_goods_movement (document_no, document_dt, mov_type, item_id, warehouse_id, location_id, lot_id, qty, prc, amount,
                                   ref_key, ref_seq, created_by, updated_by)
    VALUES ('DEMO-PY-0001', DATE '2026-11-12', 'GR', v_bolt_id, v_warehouse_id, v_location_id, v_bolt_lot_id, 50, 0.45, 22.50,
            v_gr_no, 1, 'system', 'system');
    INSERT INTO mm_onhand (item_id, warehouse_id, location_id, lot_id, onhand_qty, created_by, updated_by)
    VALUES (v_bolt_id, v_warehouse_id, v_location_id, v_bolt_lot_id, 50, 'system', 'system')
    ON CONFLICT (item_id, warehouse_id, location_id, lot_id) DO UPDATE SET onhand_qty = mm_onhand.onhand_qty + excluded.onhand_qty;
    UPDATE bc_item i
    SET onhand_qty = coalesce(i.onhand_qty, 0) + 50,
        stk_val = coalesce(i.stk_val, 0) + 22.50,
        mvg_cost = (coalesce(i.stk_val, 0) + 22.50) / (coalesce(i.onhand_qty, 0) + 50),
        updated_by = 'system', updated_at = now()
    WHERE i.id = v_bolt_id;

    -- The next invoice number of 2026-11: VI + yymm + 6 digits
    SELECT trans_no INTO v_last FROM sys_document_number WHERE trans_type = 'VI' AND period = '2611' FOR UPDATE;
    v_vi_no := 'VI2611' || lpad((coalesce(substr(v_last, 7)::bigint, 0) + 1)::text, 6, '0');
    INSERT INTO sys_document_number (trans_type, period, trans_no, created_by, updated_by)
    VALUES ('VI', '2611', v_vi_no, 'system', 'system')
    ON CONFLICT (company_id, trans_type, period) DO UPDATE SET trans_no = excluded.trans_no, updated_at = now(), updated_by = 'system';

    INSERT INTO mm_supplier_invoice (invoice_no, type, vendor_id, business_place_id, ref_no, invoice_dt, due_dt, terms, currency_code,
                                     exchange_rate, supply_amt, tax_amt, tot_amt, tot_base_amt, bal_amt, status, tax_invoice_received,
                                     remarks, created_by, updated_by)
    VALUES (v_vi_no, 'INV', v_vendor_id, v_place_id, 'MLS-INV-1002', DATE '2026-11-14', DATE '2026-12-14', 'NET_30', v_currency,
            1, 22.50, 0, 22.50, 22.50, 22.50, 'OP', true, 'Demo invoice paid in part', 'system', 'system')
    RETURNING id INTO v_invoice_id;
    INSERT INTO mm_supplier_invoice_line (supplier_invoice_id, seq, goods_receipt_line_id, item_id, qty, prc, tax_code_id, supply_amt,
                                          tax_amt, deductible, pv_amt, created_by, updated_by)
    VALUES (v_invoice_id, 1, v_gr_line_id, v_bolt_id, 50, 0.45, v_tax_id, 22.50, 0, true, 0, 'system', 'system');

    -- The next payment number of 2026-11: CP + yymm + 6 digits
    SELECT trans_no INTO v_last FROM sys_document_number WHERE trans_type = 'CP' AND period = '2611' FOR UPDATE;
    v_cp_no := 'CP2611' || lpad((coalesce(substr(v_last, 7)::bigint, 0) + 1)::text, 6, '0');
    INSERT INTO sys_document_number (trans_type, period, trans_no, created_by, updated_by)
    VALUES ('CP', '2611', v_cp_no, 'system', 'system')
    ON CONFLICT (company_id, trans_type, period) DO UPDATE SET trans_no = excluded.trans_no, updated_at = now(), updated_by = 'system';

    INSERT INTO mm_ap_payment (cls_ap_no, vendor_id, pay_method, cls_dt, ref_no, remarks, total_amt, pay_amt, currency_code,
                               exchange_rate, business_place_id, created_by, updated_by)
    VALUES (v_cp_no, v_vendor_id, 'WIRE_TRANSFER', DATE '2026-11-20', 'DEMO-PAY-2611', 'Demo partial payment', 10.00, 10.00,
            v_currency, 1, v_place_id, 'system', 'system')
    RETURNING id INTO v_payment_id;
    INSERT INTO mm_ap_clear (ap_payment_id, seq, supplier_invoice_id, cls_dt, cls_amt, fx_diff_base_amt, created_by, updated_by)
    VALUES (v_payment_id, 1, v_invoice_id, DATE '2026-11-20', 10.00, 0, 'system', 'system');
    UPDATE mm_supplier_invoice
    SET cls_amt = 10.00, bal_amt = 12.50, status = 'PA', updated_at = now(), updated_by = 'system'
    WHERE id = v_invoice_id;
END
$$;
