-- Major POSTING_TX_ITEM with its codes and ko/en names (TASK-CORE-115, posting-events.md 5.1): the txItem of a posting event line.
-- With the event_type an accounting edition chooses the account of the line.
-- Each company gets the Major under its own key. A new installation has no company yet: its rows have none until the first
-- company takes them over (--set-country), and later companies copy them (0431).
-- A row that is already there (company + code) is kept as it is, so running it again changes nothing.

INSERT INTO sys_code_major (company_id, major_code, created_by, updated_by)
SELECT c.company_id, 'POSTING_TX_ITEM', 'system', 'system'
FROM (SELECT id AS company_id FROM bc_company
      UNION ALL
      SELECT NULL WHERE NOT EXISTS (SELECT 1 FROM bc_company)) AS c
ON CONFLICT (company_id, major_code) DO NOTHING;

INSERT INTO sys_code_major_translation (major_id, lang_code, name, created_by, updated_by)
SELECT m.id, v.lang_code, v.name, 'system', 'system'
FROM sys_code_major m CROSS JOIN (VALUES
    ('ko', '전기 거래항목'),
    ('en', 'Posting Transaction Item')
) AS v (lang_code, name)
WHERE m.major_code = 'POSTING_TX_ITEM'
ON CONFLICT (major_id, lang_code) DO NOTHING;

INSERT INTO sys_code_minor (company_id, major_id, minor_code, sort_order, created_by, updated_by)
SELECT m.company_id, m.id, v.minor_code, v.sort_order, 'system', 'system'
FROM sys_code_major m CROSS JOIN (VALUES
    ('GOODS', 10),
    ('SERVICE', 20),
    ('TAX', 30),
    ('FREIGHT', 40),
    ('DISCOUNT', 50),
    ('CASH_DISCOUNT', 60),
    ('FX_DIFF', 70),
    ('STOCK', 80),
    ('SETTLEMENT', 90)
) AS v (minor_code, sort_order)
WHERE m.major_code = 'POSTING_TX_ITEM'
ON CONFLICT (major_id, minor_code) DO NOTHING;

INSERT INTO sys_code_minor_translation (minor_id, lang_code, name, created_by, updated_by)
SELECT n.id, v.lang_code, v.name, 'system', 'system'
FROM sys_code_minor n
JOIN sys_code_major m ON m.id = n.major_id
JOIN (VALUES
    ('GOODS', 'ko', '품목 금액'),
    ('GOODS', 'en', 'Goods'),
    ('SERVICE', 'ko', '서비스 금액'),
    ('SERVICE', 'en', 'Service'),
    ('TAX', 'ko', '세액'),
    ('TAX', 'en', 'Tax'),
    ('FREIGHT', 'ko', '운송비'),
    ('FREIGHT', 'en', 'Freight'),
    ('DISCOUNT', 'ko', '할인'),
    ('DISCOUNT', 'en', 'Discount'),
    ('CASH_DISCOUNT', 'ko', '입금·지급 할인'),
    ('CASH_DISCOUNT', 'en', 'Cash Discount'),
    ('FX_DIFF', 'ko', '반제 환차'),
    ('FX_DIFF', 'en', 'Exchange Difference'),
    ('STOCK', 'ko', '재고 금액'),
    ('STOCK', 'en', 'Stock'),
    ('SETTLEMENT', 'ko', '입금·지급액'),
    ('SETTLEMENT', 'en', 'Settlement')
) AS v (minor_code, lang_code, name) ON v.minor_code = n.minor_code
WHERE m.major_code = 'POSTING_TX_ITEM'
ON CONFLICT (minor_id, lang_code) DO NOTHING;
