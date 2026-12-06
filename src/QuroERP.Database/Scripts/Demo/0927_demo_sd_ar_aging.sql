-- Demo invoices for the AR aging report (--demo only, TASK-SD-041). Fictional names and numbers only.
-- BLUE RIVER MARKET (0905) gets five open invoices (OP) of the demo freight service (0903) in the default warehouse, with due
-- dates spread so that on 2026-12-05 with 30 bucket days each bucket has a balance (SD-BR-802):
--   due 2026-12-31 Current, 2026-11-20 1-30, 2026-10-20 31-60, 2026-09-20 61-90, 2026-08-01 over 90.
-- The last one is in KRW (rate 0.00074 to USD) so the report shows a second currency and its base-currency share (SD-BR-821).
-- The numbers take the next DN numbers (SD-BR-106) and move the counter on, like 0910. The lines take Location and Lot '*'.
-- It runs once: nothing is added when the customer already has an invoice or a demo input is missing.
-- An applied script is not changed. More demo data goes into a new script.
-- The counter is written with ON CONFLICT (company_id, trans_type, period), like 0910 (approved exception, TASK-CORE-089).

DO $$
DECLARE
    v_customer bigint;
    v_item bigint;
    v_item_name varchar;
    v_tax bigint;
    v_warehouse bigint;
    v_place bigint;
    v_location bigint;
    v_lot bigint;
    v_last bigint;
    v_row record;
    v_invoice bigint;
BEGIN
    SELECT c.id, c.tax_code_id INTO v_customer, v_tax FROM bc_customer c WHERE c.c_name = 'BLUE RIVER MARKET';
    SELECT i.id, i.item_name INTO v_item, v_item_name FROM bc_item i WHERE i.item_cd = 'DEMO-FREIGHT';
    SELECT w.id, w.business_place_id INTO v_warehouse, v_place FROM bc_warehouse w WHERE w.is_default ORDER BY w.id LIMIT 1;
    SELECT id INTO v_location FROM bc_location WHERE warehouse_id = v_warehouse AND location_code = '*';
    SELECT id INTO v_lot FROM mm_lot WHERE item_id = v_item AND lot_no = '*';
    IF v_customer IS NULL OR v_item IS NULL OR v_tax IS NULL OR v_warehouse IS NULL OR v_location IS NULL OR v_lot IS NULL
       OR NOT EXISTS (SELECT 1 FROM bc_currency WHERE currency_code = 'KRW')
       OR EXISTS (SELECT 1 FROM sd_sales_invoice d WHERE d.customer_id = v_customer) THEN
        RETURN;
    END IF;

    -- SD-BR-106: DN + 7 digits, after the counter and any number already used
    SELECT greatest(
               coalesce((SELECT substr(n.trans_no, 3)::bigint FROM sys_document_number n
                         WHERE n.trans_type = 'DN' AND n.period = '' AND n.trans_no ~ '^DN[0-9]{1,7}$'), 0),
               coalesce((SELECT max(substr(d.dn_no, 3)::bigint) FROM sd_sales_invoice d WHERE d.dn_no ~ '^DN[0-9]{1,7}$'), 0))
    INTO v_last;

    FOR v_row IN
        SELECT * FROM (VALUES
            (1, DATE '2026-12-01', DATE '2026-12-31', 'USD', 1::numeric, 120::numeric, 120::numeric),
            (2, DATE '2026-10-21', DATE '2026-11-20', 'USD', 1, 80, 80),
            (3, DATE '2026-09-20', DATE '2026-10-20', 'USD', 1, 150, 150),
            (4, DATE '2026-08-21', DATE '2026-09-20', 'USD', 1, 60, 60),
            (5, DATE '2026-07-02', DATE '2026-08-01', 'KRW', 0.00074, 1350000, 999)
        ) AS x (n, dn_dt, due_dt, currency_code, rate, amt, base_amt)
        ORDER BY n
    LOOP
        INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, ship_dt, due_dt, tot_dn_amt, bal_amt, remarks, terms, type, rep, ship_name,
                                      ship_addr1, ship_city, ship_state, ship_zip_code, ship_country, status, currency_code, exchange_rate,
                                      supply_amt, tax_amt, tot_base_amt, warehouse_id, business_place_id, billing_flow, created_by, updated_by)
        SELECT 'DN' || lpad((v_last + v_row.n)::text, 7, '0'), c.id, v_row.dn_dt, v_row.dn_dt, v_row.due_dt, v_row.amt, v_row.amt,
               'Demo aging invoice', c.terms, 'IV', c.rep, c.ship_name, c.ship_addr1, c.ship_city, c.ship_state, c.ship_zip_code,
               c.ship_country, 'OP', v_row.currency_code, v_row.rate, v_row.amt, 0, v_row.base_amt, v_warehouse, v_place,
               c.billing_flow, 'system', 'system'
        FROM bc_customer c WHERE c.id = v_customer
        RETURNING id INTO v_invoice;

        INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, item_name, dn_qty, dn_prc, dn_amt, dc_rate, warehouse_id,
                                           location_id, lot_id, tax_code_id, supply_amt, tax_amt, restock, created_by, updated_by)
        VALUES (v_invoice, 1, v_item, v_item_name, 1, v_row.amt, v_row.amt, 0, v_warehouse, v_location, v_lot, v_tax, v_row.amt, 0,
                false, 'system', 'system');
    END LOOP;

    INSERT INTO sys_document_number (trans_type, period, trans_no, created_by, updated_by)
    VALUES ('DN', '', 'DN' || lpad((v_last + 5)::text, 7, '0'), 'system', 'system')
    ON CONFLICT (company_id, trans_type, period) DO UPDATE SET trans_no = EXCLUDED.trans_no, updated_at = now(), updated_by = 'system';
END
$$;
