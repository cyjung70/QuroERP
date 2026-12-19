-- Demo purchase request for "요청 가져오기" on the purchase order screen (TASK-MM-064, --demo only). Fictional names.
-- One open request DEMO-PR-IMPORT (status OP, nothing ordered yet) into the default warehouse, needed by 2026-12-20:
--   line 1: 300 EA of DEMO-BOLT-10 (0903) wishing MAPLE LEAF SUPPLY (0901)
--   line 2: 40 KG of DEMO-RESIN-LOC (0915) with no wished vendor
-- Open /mm/purchase-order, pick MAPLE LEAF SUPPLY and press "요청 가져오기": both lines show; "희망 공급자 빈 줄만" leaves line 2.
-- Another vendor sees line 2 only (MM-BR-554). Ordering it is done on the screen, so the ordered quantity and status stay
-- consistent (MM-BR-553, MM-BR-555).
-- mm_purchase_request has the company key without a default (database.md "회사 키"), so every company that has the demo vendor,
-- a default warehouse and a user gets its own request, with its first user as the requester. A database without a company or
-- user yet (a new installation before --set-country and --create-admin) gets none.
-- ON CONFLICT uses the company key (company_id, request_no); running it again changes nothing.
-- An applied script is not changed. More demo data goes into a new script.

WITH c AS (
    SELECT b.id AS company_id, u.id AS requester_id, v.id AS vendor_id, w.id AS warehouse_id
    FROM bc_company b
    CROSS JOIN LATERAL (SELECT min(a.id) AS id FROM sys_app_user a WHERE a.company_id = b.id) u
    CROSS JOIN LATERAL (SELECT x.id FROM bc_vendor x WHERE x.company_id = b.id AND x.v_name = 'MAPLE LEAF SUPPLY' ORDER BY x.id LIMIT 1) v
    CROSS JOIN LATERAL (SELECT x.id FROM bc_warehouse x WHERE x.company_id = b.id AND x.is_default ORDER BY x.id LIMIT 1) w
    WHERE u.id IS NOT NULL
),
l (seq, item_cd, qty, wished) AS (
    VALUES (1, 'DEMO-BOLT-10', 300.0000, true),
           (2, 'DEMO-RESIN-LOC', 40.0000, false)
),
r AS (
    INSERT INTO mm_purchase_request (company_id, request_no, requester_id, request_dt, need_dt, status, remarks, created_by, updated_by)
    SELECT c.company_id, 'DEMO-PR-IMPORT', c.requester_id, DATE '2026-12-01', DATE '2026-12-20', 'OP',
           'Demo request to import on a purchase order', 'system', 'system'
    FROM c
    WHERE (SELECT count(*) FROM bc_item i JOIN l ON l.item_cd = i.item_cd WHERE i.company_id = c.company_id) = 2
    ON CONFLICT (company_id, request_no) DO NOTHING
    RETURNING id, company_id
)
INSERT INTO mm_purchase_request_line (company_id, purchase_request_id, seq, item_id, qty, warehouse_id, vendor_id, ordered_qty,
                                      created_by, updated_by)
SELECT r.company_id, r.id, l.seq, i.id, l.qty, c.warehouse_id, CASE WHEN l.wished THEN c.vendor_id END, 0, 'system', 'system'
FROM r
JOIN c ON c.company_id = r.company_id
CROSS JOIN l
JOIN bc_item i ON i.company_id = r.company_id AND i.item_cd = l.item_cd;
