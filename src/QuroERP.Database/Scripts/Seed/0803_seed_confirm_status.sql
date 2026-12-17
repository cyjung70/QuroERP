-- CONFIRM_STATUS codes with their ko/en names (TASK-CORE-112, document-state.md 1): DR draft, CF confirmed. A code already there
-- is kept; its name is set only when it has none. Companies made before this script get the rows after the migration
-- (sys_sync_company_seed_data, codes.md).

INSERT INTO sys_code_major (major_code, created_by, updated_by) VALUES
    ('CONFIRM_STATUS', 'system', 'system')
ON CONFLICT DO NOTHING;

INSERT INTO sys_code_major_translation (major_id, lang_code, name, created_by, updated_by)
SELECT m.id, v.lang_code, v.name, 'system', 'system'
FROM sys_code_major m JOIN (VALUES
    ('ko', '확정 상태'),
    ('en', 'Confirm Status')
) AS v (lang_code, name) ON true
WHERE m.major_code = 'CONFIRM_STATUS'
ON CONFLICT DO NOTHING;

INSERT INTO sys_code_minor (major_id, minor_code, sort_order, created_by, updated_by)
SELECT m.id, v.minor_code, v.sort_order, 'system', 'system'
FROM sys_code_major m CROSS JOIN (VALUES
    ('DR', 10),
    ('CF', 20)
) AS v (minor_code, sort_order)
WHERE m.major_code = 'CONFIRM_STATUS'
ON CONFLICT DO NOTHING;

INSERT INTO sys_code_minor_translation (minor_id, lang_code, name, created_by, updated_by)
SELECT n.id, v.lang_code, v.name, 'system', 'system'
FROM sys_code_minor n
JOIN sys_code_major m ON m.id = n.major_id
JOIN (VALUES
    ('DR', 'ko', '임시'),
    ('DR', 'en', 'Draft'),
    ('CF', 'ko', '확정'),
    ('CF', 'en', 'Confirmed')
) AS v (minor_code, lang_code, name) ON v.minor_code = n.minor_code
WHERE m.major_code = 'CONFIRM_STATUS'
ON CONFLICT DO NOTHING;
