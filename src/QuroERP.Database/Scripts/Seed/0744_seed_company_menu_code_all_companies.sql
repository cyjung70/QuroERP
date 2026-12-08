-- Menus, role menus and codes of the Seed scripts that were written without a company (TASK-CORE-104, codes.md, app-shell.md 3.2)
-- for every company in bc_company. Those scripts (menus 0722-0730, 0733, 0735, 0738-0743; codes 0732, 0736) gave their rows to
-- the first company through the transition default, so a company made before them could lack the rows, or got rows that point
-- at another company's group, role or code major.
-- 1. Repairs, only on rows that mix companies:
--    a. a Minor code gets the company of its Major (codes.md);
--    b. a role menu whose role and menu are in different companies is removed (it opens nothing); a role menu whose company is
--       not the company of its role and menu gets that company;
--    c. a menu whose parent is in another company gets the group with the same code in its own company.
-- 2. Each company gets each screen menu under its own group, unless it already has a menu for the screen path (a database
--    that has the path under another code keeps it) or the code is taken. The admin role gets Full Access to it, as in the
--    scripts above (BC-BR-214). Other roles are not assigned.
-- 3. Each company gets the AP and AR payment method codes and their ko/en names under its own Major; a code already there is
--    kept as it is.
-- A row that is already there (company + business key) is skipped, so running it again changes nothing. A database without a
-- company changes nothing: the first company takes over the Seed rows, and later companies copy them (0431).
-- An applied script is not changed. Later changes go into a new script.

-- 1a. Minor codes in the company of their Major
UPDATE sys_code_minor n
SET company_id = m.company_id, updated_at = now(), updated_by = 'system'
FROM sys_code_major m
WHERE m.id = n.major_id
  AND m.company_id IS NOT NULL
  AND n.company_id IS DISTINCT FROM m.company_id;

-- 1b. Role menus within one company
DELETE FROM sys_role_menu rm
USING sys_role r, sys_menu m
WHERE r.id = rm.role_id
  AND m.id = rm.menu_id
  AND r.company_id IS DISTINCT FROM m.company_id;

UPDATE sys_role_menu rm
SET company_id = r.company_id, updated_at = now(), updated_by = 'system'
FROM sys_role r, sys_menu m
WHERE r.id = rm.role_id
  AND m.id = rm.menu_id
  AND r.company_id IS NOT NULL
  AND r.company_id = m.company_id
  AND rm.company_id IS DISTINCT FROM r.company_id;

-- 1c. Menu parents within one company
UPDATE sys_menu c
SET parent_menu_id = op.id, updated_at = now(), updated_by = 'system'
FROM sys_menu p, sys_menu op
WHERE p.id = c.parent_menu_id
  AND p.company_id IS DISTINCT FROM c.company_id
  AND op.company_id = c.company_id
  AND op.menu_code = p.menu_code;

-- 2. Screen menus and their admin role menus for every company
CREATE TEMP TABLE seed_screen_menu (menu_code varchar, name varchar, program_id varchar, module varchar, group_code varchar)
ON COMMIT DROP;
INSERT INTO seed_screen_menu (menu_code, name, program_id, module, group_code) VALUES
    ('G1BA12', 'Locations', '/mm/location', 'mm', 'G1BA'),                                         -- 0722
    ('G2MM04', 'Pallets', '/mm/pallet', 'mm', 'G2MM'),                                             -- 0723
    ('G2MM05', 'Label Formats', '/mm/label-format', 'mm', 'G2MM'),                                 -- 0724
    ('G2MM06', 'Label Printing', '/mm/label-print', 'mm', 'G2MM'),                                 -- 0725
    ('G3SD05', 'Set Assembly', '/sd/assembly', 'sd', 'G3SD'),                                      -- 0726
    ('G2MM07', 'Lot Trace', '/mm/lot-trace', 'mm', 'G2MM'),                                        -- 0727
    ('G2MM08', 'PDA Receipt', '/mm/pda-receipt', 'mm', 'G2MM'),                                    -- 0728
    ('G2MM09', 'PDA Move', '/mm/pda-move', 'mm', 'G2MM'),                                          -- 0728
    ('G3SD06', 'PDA Issue', '/sd/pda-issue', 'sd', 'G3SD'),                                        -- 0728, 0729
    ('G2MM10', 'Stock Transfer', '/mm/stock-transfer', 'mm', 'G2MM'),                              -- 0730
    ('G2MM11', 'Pay Bills', '/mm/ap-payment', 'mm', 'G2MM'),                                       -- 0733
    ('G4RP03', 'Inventory Statement', '/mm/report-inventory-statement', 'mm', 'G4RP'),             -- 0735
    ('G3SD07', 'AR Receipt', '/sd/ar-receipt', 'sd', 'G3SD'),                                      -- 0738
    ('G3SD08', 'Credit Memo', '/sd/credit-memo', 'sd', 'G3SD'),                                    -- 0739
    ('G3SD09', 'Credit Memo Apply', '/sd/credit-memo-apply', 'sd', 'G3SD'),                        -- 0740
    ('G3SD10', 'Credit Memo Apply (Receipt)', '/sd/credit-memo-apply-receipt', 'sd', 'G3SD'),      -- 0741
    ('G4RP01', 'Open Sales Orders', '/sd/report-open-sales-order', 'sd', 'G4RP'),                  -- 0742
    ('G4RP02', 'AR Aging', '/sd/report-ar-aging', 'sd', 'G4RP');                                   -- 0743

INSERT INTO sys_menu (company_id, menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT g.company_id, s.menu_code, s.name, 'P', s.program_id, s.module, g.id, 'Y', 'system', 'system'
FROM seed_screen_menu s
JOIN sys_menu g ON g.menu_code = s.group_code
JOIN bc_company c ON c.id = g.company_id
WHERE NOT EXISTS (SELECT 1 FROM sys_menu x WHERE x.company_id = g.company_id AND x.program_id = s.program_id)
ON CONFLICT (company_id, menu_code) DO NOTHING;

INSERT INTO sys_role_menu (company_id, role_id, menu_id, full_access, created_by, updated_by)
SELECT r.company_id, r.id, m.id, 'Y', 'system', 'system'
FROM seed_screen_menu s
JOIN sys_menu m ON m.program_id = s.program_id
JOIN sys_role r ON r.company_id = m.company_id AND r.role_code = 'admin'
JOIN bc_company c ON c.id = r.company_id
WHERE NOT EXISTS (SELECT 1 FROM sys_role_menu x WHERE x.role_id = r.id AND x.menu_id = m.id);

-- 3. AP and AR payment method codes for every company
CREATE TEMP TABLE seed_payment_method (major_code varchar, minor_code varchar, sort_order integer, name_ko varchar, name_en varchar)
ON COMMIT DROP;
INSERT INTO seed_payment_method (major_code, minor_code, sort_order, name_ko, name_en)
SELECT major_code, v.minor_code, v.sort_order, v.name_ko, v.name_en
FROM (VALUES ('AP_PAYMENT_METHOD'), ('AR_PAYMENT_METHOD')) AS k (major_code)                       -- 0732, 0736
CROSS JOIN (VALUES
    ('CASH', 10, '현금', 'Cash'),
    ('MONEY_ORDER', 20, '우편환', 'Money Order'),
    ('CREDIT_CARD', 30, '신용카드', 'Credit Card'),
    ('CHECK', 40, '수표', 'Check'),
    ('WIRE_TRANSFER', 50, '계좌 이체', 'Wire Transfer')
) AS v (minor_code, sort_order, name_ko, name_en);

INSERT INTO sys_code_minor (company_id, major_id, minor_code, sort_order, created_by, updated_by)
SELECT m.company_id, m.id, s.minor_code, s.sort_order, 'system', 'system'
FROM seed_payment_method s
JOIN sys_code_major m ON m.major_code = s.major_code
JOIN bc_company c ON c.id = m.company_id
ON CONFLICT (major_id, minor_code) DO NOTHING;

INSERT INTO sys_code_minor_translation (minor_id, lang_code, name, created_by, updated_by)
SELECT n.id, t.lang_code, t.name, 'system', 'system'
FROM seed_payment_method s
JOIN sys_code_major m ON m.major_code = s.major_code
JOIN bc_company c ON c.id = m.company_id
JOIN sys_code_minor n ON n.major_id = m.id AND n.minor_code = s.minor_code
CROSS JOIN LATERAL (VALUES ('ko', s.name_ko), ('en', s.name_en)) AS t (lang_code, name)
ON CONFLICT (minor_id, lang_code) DO NOTHING;
