-- Demo draft sales orders for the sales order review grid (TASK-CORE-119, review-grid.md, --demo only). Fictional names.
-- Two drafts (confirm_status DR, document-state.md 1) of BLUE RIVER MARKET (0905), as the create API makes them with draft: true:
-- DEMO-SO-DR1 with 10 EA of DEMO-BOLT-10 (0903) and DEMO-SO-DR2 with 2 EA of DEMO-PANEL-01 (0903). A draft moves nothing and
-- counts in the home's waiting count (BC-BR-602, BC-BR-611). Open /sd/sales-order-review: both show as drafts; check them and
-- confirm, or open one and change its lines first. Confirming them is done on the screen, so the order states stay consistent.
-- A draft shipment needs a confirmed order and stock; it is made with the shipment API (draft: true), not here.
-- An applied script is not changed. More demo data goes into a new script.
-- ON CONFLICT uses the company key (company_id, so_no), as 0920 (approved exception, TASK-CORE-089).

WITH c AS (
    SELECT c.id AS customer_id, c.tax_code_id, c.rep, c.terms,
           coalesce(c.currency_code, (SELECT b.base_currency_code FROM bc_company b ORDER BY b.id LIMIT 1), 'USD') AS currency_code
    FROM bc_customer c
    WHERE c.c_name = 'BLUE RIVER MARKET'
),
bp AS (SELECT id AS business_place_id FROM bc_business_place WHERE is_default LIMIT 1),
o (so_no, item_cd, qty, prc, remarks) AS (
    VALUES ('DEMO-SO-DR1', 'DEMO-BOLT-10', 10.0000, 0.9000, 'Demo draft order from an interface'),
           ('DEMO-SO-DR2', 'DEMO-PANEL-01', 2.0000, 210.0000, 'Demo draft order to review')
),
so AS (
    INSERT INTO sd_sales_order (so_no, status, customer_id, so_dt, due_dt, currency_code, exchange_rate, billing_flow, rep, terms,
                                tot_so_amt, business_place_id, remarks, confirm_status, created_by, updated_by)
    SELECT o.so_no, 'SO', c.customer_id, DATE '2026-12-01', DATE '2026-12-31', c.currency_code, 1, 'SHIP_AND_BILL', c.rep,
           c.terms, o.qty * o.prc, bp.business_place_id, o.remarks, 'DR', 'system', 'system'
    FROM o CROSS JOIN c CROSS JOIN bp
    WHERE EXISTS (SELECT 1 FROM bc_item i WHERE i.item_cd = o.item_cd)
    ON CONFLICT (company_id, so_no) DO NOTHING
    RETURNING id, so_no
)
INSERT INTO sd_sales_order_line (sales_order_id, seq, item_id, so_qty, so_prc, so_amt, dc_rate, tax_code_id, dn_qty,
                                 created_by, updated_by)
SELECT so.id, 1, i.id, o.qty, o.prc, o.qty * o.prc, 0, c.tax_code_id, 0, 'system', 'system'
FROM so
JOIN o ON o.so_no = so.so_no
CROSS JOIN c
JOIN bc_item i ON i.item_cd = o.item_cd;
