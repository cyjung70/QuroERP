-- Demo AR receipt for the receipt screen (--demo only, TASK-SD-036). Fictional names and numbers only.
-- MAPLE HILL SUPPLY (0909) gets two more invoices of the demo freight service (0903) in the default warehouse, dated 2026-11-16
-- (120.00) and 2026-11-18 (80.00). One receipt dated 2026-11-25 by check receives 150.00 and is applied to both (SD-BR-704,
-- SD-BR-705, SD-BR-712):
--   the first takes 118.00 and a discount of 2.00, so its balance is 0 and it is closed (CL);
--   the second takes 30.00, so it is partly paid (PA) with a balance of 50.00.
-- The receipt total is 148.00, the discount total 2.00 and 2.00 is left unapplied (SD-BR-707, SD-BR-708). The open and partly
-- paid invoices of 0910 are left as they are, so "Import Invoices" offers them and the second invoice here on the receipt.
-- Everything is in USD at rate 1 like 0910, so there is no exchange difference (SD-BR-722). The DN and CR numbers come after
-- the counters and any number already used, and move the counters on (SD-BR-106, SD-BR-701).
-- It runs once: nothing is added when the demo receipt is already there or a demo input is missing.
-- An applied script is not changed. More demo data goes into a new script.
-- The counter is written with ON CONFLICT (company_id, trans_type, period), like 0913 (approved exception, TASK-CORE-089).
-- The invoice lines take Location and Lot '*' like 0910 (approved exception, TASK-CORE-067): the invoices move no stock.

DO $$
DECLARE
    v_customer bigint;
    v_item bigint;
    v_item_name varchar;
    v_tax bigint;
    v_warehouse bigint;
    v_place bigint;
    v_last bigint;
    v_dn_closed varchar;
    v_dn_part varchar;
    v_cr_no varchar;
    v_closed bigint;
    v_part bigint;
    v_receipt bigint;
BEGIN
    SELECT c.id, c.tax_code_id INTO v_customer, v_tax FROM bc_customer c WHERE c.c_name = 'MAPLE HILL SUPPLY';
    SELECT i.id, i.item_name INTO v_item, v_item_name FROM bc_item i WHERE i.item_cd = 'DEMO-FREIGHT';
    SELECT w.id, w.business_place_id INTO v_warehouse, v_place FROM bc_warehouse w WHERE w.is_default ORDER BY w.id LIMIT 1;
    IF v_customer IS NULL OR v_item IS NULL OR v_tax IS NULL OR v_warehouse IS NULL
       OR EXISTS (SELECT 1 FROM sd_ar_receipt r WHERE r.customer_id = v_customer AND r.ref_no = 'DEMO-1002') THEN
        RETURN;
    END IF;

    -- SD-BR-106: DN + 7 digits, after the counter and any number already used
    SELECT greatest(
               coalesce((SELECT substr(n.trans_no, 3)::bigint FROM sys_document_number n
                         WHERE n.trans_type = 'DN' AND n.period = '' AND n.trans_no ~ '^DN[0-9]{1,7}$'), 0),
               coalesce((SELECT max(substr(d.dn_no, 3)::bigint) FROM sd_sales_invoice d WHERE d.dn_no ~ '^DN[0-9]{1,7}$'), 0))
    INTO v_last;
    v_dn_closed := 'DN' || lpad((v_last + 1)::text, 7, '0');
    v_dn_part := 'DN' || lpad((v_last + 2)::text, 7, '0');
    INSERT INTO sys_document_number (trans_type, period, trans_no, created_by, updated_by)
    VALUES ('DN', '', v_dn_part, 'system', 'system')
    ON CONFLICT (company_id, trans_type, period) DO UPDATE SET trans_no = EXCLUDED.trans_no, updated_at = now(), updated_by = 'system';

    -- The invoices as the receipt leaves them: closed with balance 0, and partly paid with balance 50.00
    INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, ship_dt, due_dt, tot_dn_amt, bal_amt, remarks, terms, type, rep, ship_name,
                                  ship_addr1, ship_city, ship_state, ship_zip_code, ship_country, status, currency_code, exchange_rate,
                                  supply_amt, tax_amt, tot_base_amt, warehouse_id, business_place_id, billing_flow, created_by, updated_by)
    SELECT v_dn_closed, c.id, DATE '2026-11-16', DATE '2026-11-16', DATE '2026-12-16', 120, 0, 'Demo invoice received in full', c.terms,
           'IV', c.rep, c.ship_name, c.ship_addr1, c.ship_city, c.ship_state, c.ship_zip_code, c.ship_country, 'CL', 'USD', 1, 120, 0,
           120, v_warehouse, v_place, c.billing_flow, 'system', 'system'
    FROM bc_customer c WHERE c.id = v_customer
    RETURNING id INTO v_closed;

    INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, ship_dt, due_dt, tot_dn_amt, bal_amt, remarks, terms, type, rep, ship_name,
                                  ship_addr1, ship_city, ship_state, ship_zip_code, ship_country, status, currency_code, exchange_rate,
                                  supply_amt, tax_amt, tot_base_amt, warehouse_id, business_place_id, billing_flow, created_by, updated_by)
    SELECT v_dn_part, c.id, DATE '2026-11-18', DATE '2026-11-18', DATE '2026-12-18', 80, 50, 'Demo invoice received in part', c.terms,
           'IV', c.rep, c.ship_name, c.ship_addr1, c.ship_city, c.ship_state, c.ship_zip_code, c.ship_country, 'PA', 'USD', 1, 80, 0, 80,
           v_warehouse, v_place, c.billing_flow, 'system', 'system'
    FROM bc_customer c WHERE c.id = v_customer
    RETURNING id INTO v_part;

    INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, item_name, dn_qty, dn_prc, dn_amt, dc_rate, warehouse_id, location_id,
                                       lot_id, tax_code_id, supply_amt, tax_amt, restock, created_by, updated_by)
    SELECT x.invoice_id, 1, v_item, v_item_name, 1, x.amt, x.amt, 0, v_warehouse, c.id, l.id, v_tax, x.amt, 0, false, 'system', 'system'
    FROM (VALUES (v_closed, 120), (v_part, 80)) AS x (invoice_id, amt)
    JOIN bc_location c ON c.warehouse_id = v_warehouse AND c.location_code = '*'
    JOIN mm_lot l ON l.item_id = v_item AND l.lot_no = '*';

    -- SD-BR-701: CR + yymm of the receipt date + 6 digits, after the counter and any number already used
    SELECT coalesce(max(substr(x.no, 7)::bigint), 0)
    INTO v_last
    FROM (SELECT n.trans_no AS no FROM sys_document_number n WHERE n.trans_type = 'CR' AND n.period = '2611'
          UNION ALL SELECT r.cls_ar_no FROM sd_ar_receipt r) x
    WHERE x.no ~ '^CR2611[0-9]{1,6}$';
    v_cr_no := 'CR2611' || lpad((v_last + 1)::text, 6, '0');
    INSERT INTO sys_document_number (trans_type, period, trans_no, created_by, updated_by)
    VALUES ('CR', '2611', v_cr_no, 'system', 'system')
    ON CONFLICT (company_id, trans_type, period) DO UPDATE SET trans_no = EXCLUDED.trans_no, updated_at = now(), updated_by = 'system';

    INSERT INTO sd_ar_receipt (cls_ar_no, customer_id, total_amt, dc_amt, cls_dt, pay_method, remarks, ref_no, receive_amt, currency_code,
                               exchange_rate, business_place_id, created_by, updated_by)
    VALUES (v_cr_no, v_customer, 148, 2, DATE '2026-11-25', 'CHECK', 'Demo receipt for two invoices', 'DEMO-1002', 150, 'USD', 1,
            v_place, 'system', 'system')
    RETURNING id INTO v_receipt;

    INSERT INTO sd_ar_clear (ar_receipt_id, seq, sales_invoice_id, cls_dt, cls_amt, dc_amt, fx_diff_base_amt, created_by, updated_by)
    VALUES (v_receipt, 1, v_closed, DATE '2026-11-25', 118, 2, 0, 'system', 'system'),
           (v_receipt, 2, v_part, DATE '2026-11-25', 30, 0, 0, 'system', 'system');
END
$$;
