-- Company basic data (TASK-CORE-090, BC-BR-301, BC-BR-505, codes.md, database.md "마이그레이션").
-- A new company gets the basic data of the first company: the company that took over the Seed rows at installation. Seed rows are
-- the rows written by 'system'. The install command (--set-country) and the company service of the app both call
-- sys_create_company_basic_data, so the Seed and the basic data of every company come from the same rows. After each migration
-- the tool calls sys_sync_company_seed_data: Seed rows added after a company was made are copied to it. Rows a company deleted
-- before are not brought back, because only Seed rows newer than the company are copied.

-- 1. Database-wide keys that stop a second company from having its own default and consignment warehouse. The company keys
--    (company_id, warehouse_code), (company_id, is_default) and (company_id, warehouse_type) stay. Approved exception: the
--    repositories move to the company in TASK-CORE-096. The label format key goes in Seed 0731, after Seed 0510 that still uses it.
ALTER TABLE bc_warehouse DROP CONSTRAINT IF EXISTS uq_bc_warehouse_warehouse_code;
DROP INDEX IF EXISTS uq_bc_warehouse_single_default;
DROP INDEX IF EXISTS uq_bc_warehouse_single_consignment;

-- 2. Seed rows (codes and their translations, roles, menus, role menus, label formats) of the first company that the company
--    lacks. p_since NULL copies every Seed row; otherwise only Seed rows created after p_since. The first company is the source
--    and is never changed.
CREATE FUNCTION sys_copy_company_seed_data(p_company_id bigint, p_since timestamptz) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    v_source bigint := (SELECT min(id) FROM bc_company);
    v_menus bigint[];
BEGIN
    IF p_company_id IS NULL OR v_source IS NULL OR p_company_id = v_source THEN
        RETURN;
    END IF;

    INSERT INTO sys_code_major (company_id, major_code, use_yn, created_by, updated_by)
    SELECT p_company_id, s.major_code, s.use_yn, 'system', 'system'
    FROM sys_code_major s
    WHERE s.company_id = v_source AND s.created_by = 'system' AND (p_since IS NULL OR s.created_at > p_since)
    ON CONFLICT (company_id, major_code) DO NOTHING;

    INSERT INTO sys_code_major_translation (major_id, lang_code, name, created_by, updated_by)
    SELECT t.id, st.lang_code, st.name, 'system', 'system'
    FROM sys_code_major_translation st
    JOIN sys_code_major s ON s.id = st.major_id AND s.company_id = v_source
    JOIN sys_code_major t ON t.company_id = p_company_id AND t.major_code = s.major_code
    WHERE st.created_by = 'system' AND (p_since IS NULL OR st.created_at > p_since)
    ON CONFLICT (major_id, lang_code) DO NOTHING;

    INSERT INTO sys_code_minor (company_id, major_id, minor_code, sort_order, use_yn, attr1, attr2, created_by, updated_by)
    SELECT p_company_id, t.id, s.minor_code, s.sort_order, s.use_yn, s.attr1, s.attr2, 'system', 'system'
    FROM sys_code_minor s
    JOIN sys_code_major sm ON sm.id = s.major_id
    JOIN sys_code_major t ON t.company_id = p_company_id AND t.major_code = sm.major_code
    WHERE s.company_id = v_source AND s.created_by = 'system' AND (p_since IS NULL OR s.created_at > p_since)
    ON CONFLICT (major_id, minor_code) DO NOTHING;

    INSERT INTO sys_code_minor_translation (minor_id, lang_code, name, created_by, updated_by)
    SELECT t.id, st.lang_code, st.name, 'system', 'system'
    FROM sys_code_minor_translation st
    JOIN sys_code_minor s ON s.id = st.minor_id AND s.company_id = v_source
    JOIN sys_code_major sm ON sm.id = s.major_id
    JOIN sys_code_major tm ON tm.company_id = p_company_id AND tm.major_code = sm.major_code
    JOIN sys_code_minor t ON t.major_id = tm.id AND t.minor_code = s.minor_code
    WHERE st.created_by = 'system' AND (p_since IS NULL OR st.created_at > p_since)
    ON CONFLICT (minor_id, lang_code) DO NOTHING;

    INSERT INTO sys_role (company_id, role_code, sort_order, use_yn, created_by, updated_by)
    SELECT p_company_id, s.role_code, s.sort_order, s.use_yn, 'system', 'system'
    FROM sys_role s
    WHERE s.company_id = v_source AND s.created_by = 'system' AND (p_since IS NULL OR s.created_at > p_since)
    ON CONFLICT (company_id, role_code) DO NOTHING;

    -- Menus first without a parent, then the parent of the menus just added, by the parent's menu code
    WITH added AS (
        INSERT INTO sys_menu (company_id, menu_code, name, type, program_id, module, valid_flag, created_by, updated_by)
        SELECT p_company_id, s.menu_code, s.name, s.type, s.program_id, s.module, s.valid_flag, 'system', 'system'
        FROM sys_menu s
        WHERE s.company_id = v_source AND s.created_by = 'system' AND (p_since IS NULL OR s.created_at > p_since)
        ON CONFLICT (company_id, menu_code) DO NOTHING
        RETURNING id)
    SELECT array_agg(id) INTO v_menus FROM added;

    UPDATE sys_menu t
    SET parent_menu_id = tp.id
    FROM sys_menu s
    JOIN sys_menu sp ON sp.id = s.parent_menu_id
    JOIN sys_menu tp ON tp.company_id = p_company_id AND tp.menu_code = sp.menu_code
    WHERE t.id = ANY(coalesce(v_menus, '{}')) AND s.company_id = v_source AND s.menu_code = t.menu_code;

    INSERT INTO sys_role_menu (company_id, role_id, menu_id, full_access, created_by, updated_by)
    SELECT p_company_id, tr.id, tm.id, s.full_access, 'system', 'system'
    FROM sys_role_menu s
    JOIN sys_role sr ON sr.id = s.role_id
    JOIN sys_menu sm ON sm.id = s.menu_id
    JOIN sys_role tr ON tr.company_id = p_company_id AND tr.role_code = sr.role_code
    JOIN sys_menu tm ON tm.company_id = p_company_id AND tm.menu_code = sm.menu_code
    WHERE s.company_id = v_source AND s.created_by = 'system' AND (p_since IS NULL OR s.created_at > p_since)
    ON CONFLICT (role_id, menu_id) DO NOTHING;

    INSERT INTO bc_label_format (company_id, label_type, output_kind, width_mm, height_mm, dpi, fields, use_yn, created_by, updated_by)
    SELECT p_company_id, s.label_type, s.output_kind, s.width_mm, s.height_mm, s.dpi, s.fields, s.use_yn, 'system', 'system'
    FROM bc_label_format s
    WHERE s.company_id = v_source AND s.created_by = 'system' AND (p_since IS NULL OR s.created_at > p_since)
    ON CONFLICT (company_id, label_type) DO NOTHING;
END
$$;

-- 3. Basic data of a new company (BC-BR-301): the default business place with the company name (BC-BR-319), the default and the
--    consignment warehouse with their system locations ('*'), the inventory setting, the NONE tax code and the Seed rows.
--    Country values (decimals, country tax codes) are the caller's, with sys_add_country_tax_codes. The first company keeps the
--    installation rows it took over.
CREATE FUNCTION sys_create_company_basic_data(p_company_id bigint) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    v_source bigint := (SELECT min(id) FROM bc_company);
    v_place bigint;
BEGIN
    IF p_company_id IS NULL OR v_source IS NULL OR p_company_id = v_source THEN
        RETURN;
    END IF;

    INSERT INTO bc_business_place (company_id, business_place_code, business_place_name, is_default, created_by, updated_by)
    SELECT p_company_id, s.business_place_code, c.name, true, 'system', 'system'
    FROM bc_business_place s
    JOIN bc_company c ON c.id = p_company_id
    WHERE s.company_id = v_source AND s.is_default
    ON CONFLICT (company_id, business_place_code) DO NOTHING;
    SELECT id INTO v_place FROM bc_business_place WHERE company_id = p_company_id AND is_default;

    INSERT INTO bc_warehouse (company_id, warehouse_code, warehouse_name, warehouse_type, is_default, use_yn, business_place_id,
                              created_by, updated_by)
    SELECT p_company_id, s.warehouse_code, s.warehouse_name, s.warehouse_type, s.is_default, true, v_place, 'system', 'system'
    FROM bc_warehouse s
    WHERE s.company_id = v_source AND (s.is_default OR s.warehouse_type = 'CONSIGNMENT')
    ON CONFLICT (company_id, warehouse_code) DO NOTHING;

    INSERT INTO bc_location (company_id, warehouse_id, location_code, location_name, is_system, use_yn, created_by, updated_by)
    SELECT p_company_id, t.id, s.location_code, s.location_name, true, true, 'system', 'system'
    FROM bc_location s
    JOIN bc_warehouse sw ON sw.id = s.warehouse_id
    JOIN bc_warehouse t ON t.company_id = p_company_id AND t.warehouse_code = sw.warehouse_code
    WHERE s.company_id = v_source AND s.is_system
    ON CONFLICT (warehouse_id, location_code) DO NOTHING;

    INSERT INTO mm_inventory_setting (company_id, created_by, updated_by)
    SELECT p_company_id, 'system', 'system'
    WHERE NOT EXISTS (SELECT 1 FROM mm_inventory_setting WHERE company_id = p_company_id);

    PERFORM sys_add_country_tax_codes(p_company_id, NULL);
    PERFORM sys_copy_company_seed_data(p_company_id, NULL);
END
$$;

-- 4. Default tax codes of a country (BC-BR-505), with Korean and English names; NULL adds only NONE. Codes the company already has
--    are kept as they are, so a country change adds the new country's codes and keeps the old ones. A test keeps the codes, kinds
--    and rates equal to the Domain country profiles.
CREATE FUNCTION sys_add_country_tax_codes(p_company_id bigint, p_country_code varchar) RETURNS void
LANGUAGE sql AS $$
    WITH defaults (country_code, tax_code, tax_kind, rate, name_ko, name_en) AS (
        VALUES ('US', 'EXEMPT', 'SALES_TAX_EXEMPT', 0::numeric, '면세', 'Tax exempt'),
               ('KR', 'VAT10', 'VAT_STANDARD', 10::numeric, '과세 10%', 'VAT 10%'),
               ('KR', 'VAT0', 'VAT_ZERO', 0::numeric, '영세율', 'Zero-rated'),
               ('KR', 'VATEX', 'VAT_EXEMPT', 0::numeric, '면세', 'VAT exempt'),
               (NULL, 'NONE', 'NONE', 0::numeric, '세금 없음', 'No tax')),
    wanted AS (
        SELECT * FROM defaults WHERE country_code IS NULL OR country_code = p_country_code),
    added AS (
        INSERT INTO bc_tax_code (company_id, tax_code, tax_kind, rate, created_by, updated_by)
        SELECT p_company_id, tax_code, tax_kind, rate, 'system', 'system' FROM wanted
        ON CONFLICT (company_id, tax_code) DO NOTHING
        RETURNING id, tax_code)
    INSERT INTO bc_tax_code_translation (tax_code_id, lang_code, name, created_by, updated_by)
    SELECT a.id, n.lang_code, n.name, 'system', 'system'
    FROM added a
    JOIN wanted w ON w.tax_code = a.tax_code
    CROSS JOIN LATERAL (VALUES ('ko', w.name_ko), ('en', w.name_en)) n (lang_code, name)
    ON CONFLICT (tax_code_id, lang_code) DO NOTHING;
$$;

-- 5. After a migration: Seed rows added since each company was made reach every company (codes.md)
CREATE FUNCTION sys_sync_company_seed_data() RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    v_company record;
BEGIN
    FOR v_company IN SELECT id, created_at FROM bc_company WHERE id <> (SELECT min(id) FROM bc_company) ORDER BY id LOOP
        PERFORM sys_copy_company_seed_data(v_company.id, v_company.created_at);
    END LOOP;
END
$$;
