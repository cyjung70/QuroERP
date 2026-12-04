-- Demo Credit Memo (price adjustment) for the Credit Memo screen (--demo only). Fictional names and numbers only.
-- MAPLE HILL SUPPLY (0909) gets one open Credit Memo dated 2026-11-15 for the reason "Price Adjustment" (SD-BR-208) with two
-- lines: 10 demo bolts at 0.50 and 1 demo freight service at 15.00 (0903), with the customer's tax code and no tax, like the
-- demo invoices of 0910. Qty and amounts are stored negative and the balance is the total (SD-BR-201, SD-BR-209); it is not
-- applied, so the screen can change and delete it (SD-BR-203). No stock moves: the lines take Location and Lot '*' and
-- restock false (SD-BR-205). The number is CM + yymm + 6 digits from the counter the API uses (SD-BR-206).
-- It runs once: nothing is added when the customer already has a Credit Memo or a demo input is missing.
-- An applied script is not changed. More demo data goes into a new script.
-- The counter is written with ON CONFLICT (company_id, trans_type, period), like 0910 (approved exception, TASK-CORE-089).

DO $$
DECLARE
    v_customer bigint;
    v_tax bigint;
    v_warehouse bigint;
    v_place bigint;
    v_location bigint;
    v_bolt bigint;
    v_bolt_name varchar;
    v_bolt_lot bigint;
    v_freight bigint;
    v_freight_name varchar;
    v_freight_lot bigint;
    v_currency varchar;
    v_last bigint;
    v_cm_no varchar;
    v_memo bigint;
BEGIN
    SELECT c.id, c.tax_code_id INTO v_customer, v_tax FROM bc_customer c WHERE c.c_name = 'MAPLE HILL SUPPLY';
    SELECT w.id, w.business_place_id INTO v_warehouse, v_place FROM bc_warehouse w WHERE w.is_default ORDER BY w.id LIMIT 1;
    SELECT id INTO v_location FROM bc_location WHERE warehouse_id = v_warehouse AND location_code = '*';
    SELECT i.id, i.item_name INTO v_bolt, v_bolt_name FROM bc_item i WHERE i.item_cd = 'DEMO-BOLT-10';
    SELECT i.id, i.item_name INTO v_freight, v_freight_name FROM bc_item i WHERE i.item_cd = 'DEMO-FREIGHT';
    SELECT id INTO v_bolt_lot FROM mm_lot WHERE item_id = v_bolt AND lot_no = '*';
    SELECT id INTO v_freight_lot FROM mm_lot WHERE item_id = v_freight AND lot_no = '*';
    -- The company row comes with --set-country; without it the base currency is USD (like 0303)
    v_currency := coalesce((SELECT base_currency_code FROM bc_company ORDER BY id LIMIT 1), 'USD');
    IF v_customer IS NULL OR v_tax IS NULL OR v_warehouse IS NULL OR v_location IS NULL OR v_bolt IS NULL OR v_freight IS NULL
       OR v_bolt_lot IS NULL OR v_freight_lot IS NULL
       OR EXISTS (SELECT 1 FROM sd_sales_invoice d WHERE d.customer_id = v_customer AND d.type = 'CM') THEN
        RETURN;
    END IF;

    -- SD-BR-206: CM + yymm of the Credit Memo date + 6 digits, after the counter and any number already used
    SELECT coalesce(max(substr(x.no, 7)::bigint), 0)
    INTO v_last
    FROM (SELECT n.trans_no AS no FROM sys_document_number n WHERE n.trans_type = 'CM' AND n.period = '2611'
          UNION ALL SELECT d.dn_no FROM sd_sales_invoice d WHERE d.type = 'CM') x
    WHERE x.no ~ '^CM2611[0-9]{1,6}$';
    v_cm_no := 'CM2611' || lpad((v_last + 1)::text, 6, '0');
    INSERT INTO sys_document_number (trans_type, period, trans_no, created_by, updated_by)
    VALUES ('CM', '2611', v_cm_no, 'system', 'system')
    ON CONFLICT (company_id, trans_type, period) DO UPDATE SET trans_no = EXCLUDED.trans_no, updated_at = now(), updated_by = 'system';

    INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, ship_dt, due_dt, tot_dn_amt, bal_amt, remarks, type, status, rep, currency_code,
                                  exchange_rate, supply_amt, tax_amt, tot_base_amt, warehouse_id, business_place_id, cm_reason01, cm_reason02,
                                  cm_reason03, cm_reason04, cm_reason05, cm_reason06, cm_reason07, cm_reason08, created_by, updated_by)
    SELECT v_cm_no, c.id, DATE '2026-11-15', DATE '2026-11-15', DATE '2026-11-15', -20, -20, 'Demo price adjustment', 'CM', 'OP', c.rep,
           v_currency, 1, -20, 0, -20, v_warehouse, v_place, false, true, false, false, false, false, false, false, 'system', 'system'
    FROM bc_customer c WHERE c.id = v_customer
    RETURNING id INTO v_memo;

    INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, item_name, dn_qty, dn_prc, dn_amt, dc_rate, warehouse_id, location_id,
                                       lot_id, tax_code_id, supply_amt, tax_amt, restock, created_by, updated_by)
    VALUES (v_memo, 1, v_bolt, v_bolt_name, -10, 0.5, -5, 0, v_warehouse, v_location, v_bolt_lot, v_tax, -5, 0, false, 'system', 'system'),
           (v_memo, 2, v_freight, v_freight_name, -1, 15, -15, 0, v_warehouse, v_location, v_freight_lot, v_tax, -15, 0, false, 'system',
            'system');
END
$$;
