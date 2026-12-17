-- Major CONFIRM_STATUS with its codes and ko/en names (TASK-CORE-112, document-state.md 1, BC-BR-601): DR draft, CF confirmed.
-- Each company gets the Major under its own key. A new installation has no company yet: its rows have none until the first
-- company takes them over (--set-country), and later companies copy them (0431).
-- A row that is already there (company + code) is kept as it is, so running it again changes nothing.

INSERT INTO sys_code_major (company_id, major_code, created_by, updated_by)
SELECT c.company_id, 'CONFIRM_STATUS', 'system', 'system'
FROM (SELECT id AS company_id FROM bc_company
      UNION ALL
      SELECT NULL WHERE NOT EXISTS (SELECT 1 FROM bc_company)) AS c
ON CONFLICT (company_id, major_code) DO NOTHING;

INSERT INTO sys_code_major_translation (major_id, lang_code, name, created_by, updated_by)
SELECT m.id, v.lang_code, v.name, 'system', 'system'
FROM sys_code_major m CROSS JOIN (VALUES
    ('ko', '확정 상태'),
    ('en', 'Confirm Status')
) AS v (lang_code, name)
WHERE m.major_code = 'CONFIRM_STATUS'
ON CONFLICT (major_id, lang_code) DO NOTHING;

INSERT INTO sys_code_minor (company_id, major_id, minor_code, sort_order, created_by, updated_by)
SELECT m.company_id, m.id, v.minor_code, v.sort_order, 'system', 'system'
FROM sys_code_major m CROSS JOIN (VALUES
    ('DR', 10),
    ('CF', 20)
) AS v (minor_code, sort_order)
WHERE m.major_code = 'CONFIRM_STATUS'
ON CONFLICT (major_id, minor_code) DO NOTHING;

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
ON CONFLICT (minor_id, lang_code) DO NOTHING;
