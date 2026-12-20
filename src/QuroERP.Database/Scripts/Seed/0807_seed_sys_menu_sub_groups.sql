-- Default sub-groups of the side menu and the move of the seeded screen menus under them (TASK-CORE-153, app-shell.md 3.1
-- "기본 소제목" and "기존 회사 이관"). The menu has two levels: module (top-level M) -> sub-group (M inside a module) -> screen (P).
-- 1. Each company gets the 22 sub-groups of the table under its own module with the same code (top-level M). The module value
--    is the module's, the name is the en name (the screen shows the resource Menu.<menu_code>). A code the company already has
--    is kept as it is. A company without the module gets none of its sub-groups.
-- 2. A screen menu of the table moves under the company's sub-group only while it is still where the seed put it: type P and
--    its parent is the module named by the first 4 characters of its code (G3SD01 under G3SD). The screens with another module's
--    code (G2MM20, G3SD01, G3SD13 -> G1BAS2; G3SD06 -> G2MMS5) move too. menu_code, module, valid_flag and role menus stay.
--    The target must be a sub-group (M directly under a top-level menu), so no third level is made.
-- 3. A menu the company moved elsewhere, and menus, modules and sub-groups the company made, are left as they are.
-- A new installation has no company yet: the rules apply to the rows without a company, and the first company takes them over.
-- Running it again changes nothing. Screen menu seeds after this script put new screens under the sub-groups (app-shell.md 3.2).
-- An applied script is not changed. Later changes go into a new script.

-- 1. Sub-groups under each company's modules
INSERT INTO sys_menu (company_id, menu_code, name, type, module, parent_menu_id, valid_flag, created_by, updated_by)
SELECT g.company_id, v.menu_code, v.name, 'M', g.module, g.id, 'Y', 'system', 'system'
FROM (VALUES
    ('G1BAS1', 'Items', 'G1BA'),
    ('G1BAS2', 'Business Partners', 'G1BA'),
    ('G1BAS3', 'Prices', 'G1BA'),
    ('G1BAS4', 'Warehouses', 'G1BA'),
    ('G1BAS5', 'Codes', 'G1BA'),
    ('G2MMS1', 'Purchasing', 'G2MM'),
    ('G2MMS2', 'Receiving & Payables', 'G2MM'),
    ('G2MMS3', 'Inventory', 'G2MM'),
    ('G2MMS4', 'Pallets & Labels', 'G2MM'),
    ('G2MMS5', 'PDA', 'G2MM'),
    ('G2MMS6', 'Closing', 'G2MM'),
    ('G3SDS1', 'Quotes & Orders', 'G3SD'),
    ('G3SDS2', 'Shipping', 'G3SD'),
    ('G3SDS3', 'Billing & Receivables', 'G3SD'),
    ('G4RPS1', 'Sales', 'G4RP'),
    ('G4RPS2', 'Customers & AR', 'G4RP'),
    ('G4RPS3', 'Vendors & AP', 'G4RP'),
    ('G4RPS4', 'Inventory', 'G4RP'),
    ('G4RPS5', 'Tax', 'G4RP'),
    ('G5ADS1', 'Company & Localization', 'G5AD'),
    ('G5ADS2', 'Tax', 'G5AD'),
    ('G5ADS3', 'Users & Access', 'G5AD')
) AS v (menu_code, name, module_code)
JOIN sys_menu g ON g.menu_code = v.module_code AND g.type = 'M' AND g.parent_menu_id IS NULL
ON CONFLICT (company_id, menu_code) DO NOTHING;

-- 2. Screen menus still under their seeded module move under the sub-group of the same company
UPDATE sys_menu c
SET parent_menu_id = s.id, updated_at = now(), updated_by = 'system'
FROM (VALUES
    ('G1BA01', 'G1BAS1'), ('G1BA04', 'G1BAS1'), ('G1BA06', 'G1BAS1'), ('G1BA08', 'G1BAS1'), ('G1BA09', 'G1BAS1'), ('G1BA14', 'G1BAS1'),
    ('G1BA10', 'G1BAS2'), ('G1BA13', 'G1BAS2'), ('G2MM20', 'G1BAS2'), ('G3SD01', 'G1BAS2'), ('G3SD13', 'G1BAS2'),
    ('G1BA05', 'G1BAS3'), ('G1BA07', 'G1BAS3'),
    ('G1BA11', 'G1BAS4'), ('G1BA12', 'G1BAS4'),
    ('G1BA02', 'G1BAS5'), ('G1BA03', 'G1BAS5'),
    ('G2MM01', 'G2MMS1'), ('G2MM16', 'G2MMS1'), ('G2MM19', 'G2MMS1'), ('G2MM21', 'G2MMS1'),
    ('G2MM02', 'G2MMS2'), ('G2MM03', 'G2MMS2'), ('G2MM11', 'G2MMS2'), ('G2MM13', 'G2MMS2'), ('G2MM14', 'G2MMS2'), ('G2MM22', 'G2MMS2'),
    ('G2MM23', 'G2MMS2'),
    ('G2MM07', 'G2MMS3'), ('G2MM10', 'G2MMS3'), ('G2MM12', 'G2MMS3'), ('G2MM15', 'G2MMS3'),
    ('G2MM04', 'G2MMS4'), ('G2MM05', 'G2MMS4'), ('G2MM06', 'G2MMS4'),
    ('G2MM08', 'G2MMS5'), ('G2MM09', 'G2MMS5'), ('G3SD06', 'G2MMS5'),
    ('G2MM17', 'G2MMS6'), ('G2MM18', 'G2MMS6'),
    ('G3SD02', 'G3SDS1'), ('G3SD11', 'G3SDS1'), ('G3SD12', 'G3SDS1'), ('G3SD15', 'G3SDS1'), ('G3SD16', 'G3SDS1'), ('G3SD17', 'G3SDS1'),
    ('G3SD18', 'G3SDS1'),
    ('G3SD03', 'G3SDS2'), ('G3SD05', 'G3SDS2'), ('G3SD19', 'G3SDS2'),
    ('G3SD04', 'G3SDS3'), ('G3SD07', 'G3SDS3'), ('G3SD08', 'G3SDS3'), ('G3SD09', 'G3SDS3'), ('G3SD10', 'G3SDS3'), ('G3SD14', 'G3SDS3'),
    ('G4RP01', 'G4RPS1'), ('G4RP12', 'G4RPS1'), ('G4RP14', 'G4RPS1'), ('G4RP16', 'G4RPS1'), ('G4RP17', 'G4RPS1'), ('G4RP29', 'G4RPS1'),
    ('G4RP30', 'G4RPS1'),
    ('G4RP02', 'G4RPS2'), ('G4RP13', 'G4RPS2'), ('G4RP19', 'G4RPS2'), ('G4RP20', 'G4RPS2'), ('G4RP23', 'G4RPS2'), ('G4RP26', 'G4RPS2'),
    ('G4RP27', 'G4RPS2'), ('G4RP28', 'G4RPS2'), ('G4RP31', 'G4RPS2'), ('G4RP32', 'G4RPS2'),
    ('G4RP04', 'G4RPS3'), ('G4RP05', 'G4RPS3'), ('G4RP06', 'G4RPS3'), ('G4RP07', 'G4RPS3'), ('G4RP37', 'G4RPS3'),
    ('G4RP03', 'G4RPS4'), ('G4RP10', 'G4RPS4'), ('G4RP35', 'G4RPS4'), ('G4RP36', 'G4RPS4'),
    ('G4RP11', 'G4RPS5'), ('G4RP33', 'G4RPS5'), ('G4RP34', 'G4RPS5'),
    ('G5AD01', 'G5ADS1'), ('G5AD02', 'G5ADS1'), ('G5AD06', 'G5ADS1'), ('G5AD09', 'G5ADS1'),
    ('G5AD07', 'G5ADS2'), ('G5AD08', 'G5ADS2'),
    ('G5AD03', 'G5ADS3'), ('G5AD04', 'G5ADS3'), ('G5AD05', 'G5ADS3')
) AS v (menu_code, sub_group_code),
    sys_menu p, sys_menu s, sys_menu sm
WHERE c.menu_code = v.menu_code
  AND c.type = 'P'
  AND p.id = c.parent_menu_id
  AND p.company_id IS NOT DISTINCT FROM c.company_id
  AND p.menu_code = left(c.menu_code, 4)
  AND p.type = 'M'
  AND p.parent_menu_id IS NULL
  AND s.company_id IS NOT DISTINCT FROM c.company_id
  AND s.menu_code = v.sub_group_code
  AND s.type = 'M'
  AND sm.id = s.parent_menu_id
  AND sm.parent_menu_id IS NULL;
