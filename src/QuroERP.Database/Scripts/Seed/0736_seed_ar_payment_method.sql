-- AR_PAYMENT_METHOD codes with their ko/en names (TASK-SD-035, SD-BR-702). The migrated data has the same codes, so a code
-- already there is kept as it is; its name is set only when it has none.

INSERT INTO sys_code_minor (major_id, minor_code, sort_order, created_by, updated_by)
SELECT m.id, v.minor_code, v.sort_order, 'system', 'system'
FROM sys_code_major m CROSS JOIN (VALUES
    ('CASH', 10),
    ('MONEY_ORDER', 20),
    ('CREDIT_CARD', 30),
    ('CHECK', 40),
    ('WIRE_TRANSFER', 50)
) AS v (minor_code, sort_order)
WHERE m.major_code = 'AR_PAYMENT_METHOD'
ON CONFLICT DO NOTHING;

INSERT INTO sys_code_minor_translation (minor_id, lang_code, name, created_by, updated_by)
SELECT n.id, v.lang_code, v.name, 'system', 'system'
FROM sys_code_minor n
JOIN sys_code_major m ON m.id = n.major_id
JOIN (VALUES
    ('CASH', 'ko', '현금'),
    ('CASH', 'en', 'Cash'),
    ('MONEY_ORDER', 'ko', '우편환'),
    ('MONEY_ORDER', 'en', 'Money Order'),
    ('CREDIT_CARD', 'ko', '신용카드'),
    ('CREDIT_CARD', 'en', 'Credit Card'),
    ('CHECK', 'ko', '수표'),
    ('CHECK', 'en', 'Check'),
    ('WIRE_TRANSFER', 'ko', '계좌 이체'),
    ('WIRE_TRANSFER', 'en', 'Wire Transfer')
) AS v (minor_code, lang_code, name) ON v.minor_code = n.minor_code
WHERE m.major_code = 'AR_PAYMENT_METHOD'
ON CONFLICT DO NOTHING;
