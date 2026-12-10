-- Multi-company 2 (TASK-CORE-087): the company key company_id on every company table (database.md "회사 키").
-- Generated from the migrated schema of 0001-0423, then reviewed. Shared tables and *_translation tables get no company key.
-- Transition (TASK-CORE-087 decisions): company_id is NULL-able with the default sys_default_company_id() (the smallest company),
-- and the old one-column UNIQUE keys stay next to the new (company_id, key) keys, because applied Seed and Demo scripts use them
-- in ON CONFLICT. TASK-CORE-102 makes company_id NOT NULL and drops the default, the function and the old keys.
-- 1. Tables with migrated data keep their rows: add company_id and fill it with the existing company.
-- 2. Every other company table is dropped and recreated with company_id right after id (its development data is lost).
--    System rows (settings, label formats, tax codes, number rules, business place, the default and the consignment
--    warehouse and their * Locations)
--    are carried over with their ids. A database without a company keeps them with company_id NULL;
--    the first company created by --set-country takes them over.
-- An applied script is not changed. Later changes go into a new script.

CREATE FUNCTION sys_default_company_id() RETURNS bigint LANGUAGE sql STABLE AS 'SELECT min(id) FROM bc_company';

-- 1. Tables that keep their data
-- bc_exchange_rate
ALTER TABLE bc_exchange_rate ADD COLUMN company_id bigint DEFAULT sys_default_company_id();
UPDATE bc_exchange_rate SET company_id = sys_default_company_id();
ALTER TABLE bc_exchange_rate ADD CONSTRAINT fk_bc_exchange_rate_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE bc_exchange_rate ADD CONSTRAINT uq_bc_exchange_rate_company_id_rate_dt_currency_code UNIQUE (company_id, rate_dt, currency_code);
-- sys_code_major
ALTER TABLE sys_code_major ADD COLUMN company_id bigint DEFAULT sys_default_company_id();
UPDATE sys_code_major SET company_id = sys_default_company_id();
ALTER TABLE sys_code_major ADD CONSTRAINT fk_sys_code_major_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE sys_code_major ADD CONSTRAINT uq_sys_code_major_company_id_major_code UNIQUE (company_id, major_code);
-- sys_code_minor
ALTER TABLE sys_code_minor ADD COLUMN company_id bigint DEFAULT sys_default_company_id();
UPDATE sys_code_minor SET company_id = sys_default_company_id();
ALTER TABLE sys_code_minor ADD CONSTRAINT fk_sys_code_minor_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sys_code_minor_company_id ON sys_code_minor (company_id);
-- sys_menu
ALTER TABLE sys_menu ADD COLUMN company_id bigint DEFAULT sys_default_company_id();
UPDATE sys_menu SET company_id = sys_default_company_id();
ALTER TABLE sys_menu ADD CONSTRAINT fk_sys_menu_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE sys_menu ADD CONSTRAINT uq_sys_menu_company_id_menu_code UNIQUE (company_id, menu_code);
-- sys_role_menu
ALTER TABLE sys_role_menu ADD COLUMN company_id bigint DEFAULT sys_default_company_id();
UPDATE sys_role_menu SET company_id = sys_default_company_id();
ALTER TABLE sys_role_menu ADD CONSTRAINT fk_sys_role_menu_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sys_role_menu_company_id ON sys_role_menu (company_id);
-- sys_role
ALTER TABLE sys_role ADD COLUMN company_id bigint DEFAULT sys_default_company_id();
UPDATE sys_role SET company_id = sys_default_company_id();
ALTER TABLE sys_role ADD CONSTRAINT fk_sys_role_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE sys_role ADD CONSTRAINT uq_sys_role_company_id_role_code UNIQUE (company_id, role_code);
-- sys_app_user
ALTER TABLE sys_app_user ADD COLUMN company_id bigint DEFAULT sys_default_company_id();
UPDATE sys_app_user SET company_id = sys_default_company_id();
ALTER TABLE sys_app_user ADD CONSTRAINT fk_sys_app_user_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE sys_app_user ADD CONSTRAINT uq_sys_app_user_company_id_userid UNIQUE (company_id, userid);
-- sys_user_login_log
ALTER TABLE sys_user_login_log ADD COLUMN company_id bigint DEFAULT sys_default_company_id();
UPDATE sys_user_login_log SET company_id = sys_default_company_id();
ALTER TABLE sys_user_login_log ADD CONSTRAINT fk_sys_user_login_log_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sys_user_login_log_company_id ON sys_user_login_log (company_id);
-- sys_password_history
ALTER TABLE sys_password_history ADD COLUMN company_id bigint DEFAULT sys_default_company_id();
UPDATE sys_password_history SET company_id = sys_default_company_id();
ALTER TABLE sys_password_history ADD CONSTRAINT fk_sys_password_history_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sys_password_history_company_id ON sys_password_history (company_id);
-- sys_auto_login_token
ALTER TABLE sys_auto_login_token ADD COLUMN company_id bigint DEFAULT sys_default_company_id();
UPDATE sys_auto_login_token SET company_id = sys_default_company_id();
ALTER TABLE sys_auto_login_token ADD CONSTRAINT fk_sys_auto_login_token_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sys_auto_login_token_company_id ON sys_auto_login_token (company_id);
-- sd_sales_order_closing
ALTER TABLE sd_sales_order_closing ADD COLUMN company_id bigint DEFAULT sys_default_company_id();
UPDATE sd_sales_order_closing SET company_id = sys_default_company_id();
ALTER TABLE sd_sales_order_closing ADD CONSTRAINT fk_sd_sales_order_closing_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE sd_sales_order_closing ADD CONSTRAINT uq_sd_sales_order_closing_company_id_close_dt UNIQUE (company_id, close_dt);
-- sys_api_client
ALTER TABLE sys_api_client ALTER COLUMN company_id SET DEFAULT sys_default_company_id();
ALTER TABLE sys_api_client ADD CONSTRAINT uq_sys_api_client_company_id_client_code UNIQUE (company_id, client_code);

-- 2a. Keep the system rows of the recreated tables
CREATE TEMP TABLE keep_sys_decimal_setting ON COMMIT DROP AS SELECT * FROM sys_decimal_setting;
CREATE TEMP TABLE keep_mm_inventory_setting ON COMMIT DROP AS SELECT * FROM mm_inventory_setting;
CREATE TEMP TABLE keep_bc_label_format ON COMMIT DROP AS SELECT * FROM bc_label_format;
CREATE TEMP TABLE keep_bc_field_policy ON COMMIT DROP AS SELECT * FROM bc_field_policy;
CREATE TEMP TABLE keep_sys_ui_setting ON COMMIT DROP AS SELECT * FROM sys_ui_setting;
CREATE TEMP TABLE keep_sys_document_number ON COMMIT DROP AS SELECT * FROM sys_document_number;
CREATE TEMP TABLE keep_bc_tax_area ON COMMIT DROP AS SELECT * FROM bc_tax_area;
CREATE TEMP TABLE keep_bc_tax_area_rate ON COMMIT DROP AS SELECT * FROM bc_tax_area_rate;
CREATE TEMP TABLE keep_bc_tax_code ON COMMIT DROP AS SELECT * FROM bc_tax_code;
CREATE TEMP TABLE keep_bc_business_place ON COMMIT DROP AS SELECT * FROM bc_business_place;
CREATE TEMP TABLE keep_bc_warehouse ON COMMIT DROP AS SELECT * FROM bc_warehouse WHERE is_default OR warehouse_type = 'CONSIGNMENT';
CREATE TEMP TABLE keep_bc_location ON COMMIT DROP AS SELECT * FROM bc_location WHERE location_code = '*' AND warehouse_id IN (SELECT id FROM keep_bc_warehouse);
DELETE FROM bc_item_translation;
DELETE FROM bc_tax_code_translation WHERE tax_code_id NOT IN (SELECT id FROM keep_bc_tax_code);
UPDATE sys_app_user SET default_warehouse_id = NULL WHERE default_warehouse_id NOT IN (SELECT id FROM keep_bc_warehouse);

-- 2b. Drop and recreate
DROP TABLE bc_alternate_item_group, bc_business_place, bc_cart_item, bc_customer, bc_field_policy, bc_item, bc_label_format, bc_location, bc_purchase_price, bc_sales_price, bc_tax_area, bc_tax_area_rate, bc_tax_code, bc_vendor, bc_warehouse, mm_ap_clear, mm_ap_payment, mm_assembly, mm_assembly_line, mm_goods_issue, mm_goods_issue_line, mm_goods_movement, mm_goods_receipt, mm_goods_receipt_line, mm_goods_return, mm_goods_return_line, mm_inventory_setting, mm_label_print, mm_lot, mm_lot_link, mm_monthly_inventory, mm_onhand, mm_pallet, mm_pallet_event, mm_purchase_order, mm_purchase_order_line, mm_purchase_simulation, mm_purchase_simulation_line, mm_stock_count, mm_stock_count_line, mm_stock_transfer, mm_stock_transfer_line, mm_supplier_invoice, mm_supplier_invoice_line, mm_unplanned_receipt, mm_unplanned_receipt_line, sd_ar_clear, sd_ar_receipt, sd_bom, sd_cm_apply, sd_cm_clear, sd_customer_opening_balance, sd_customer_tax_exemption, sd_discount_rate, sd_mrp_part, sd_mrp_product, sd_mrp_run, sd_production_result, sd_production_result_line, sd_sales_invoice, sd_sales_invoice_line, sd_sales_order, sd_sales_order_line, sd_shipment, sd_shipment_line, sys_decimal_setting, sys_document_number, sys_ui_setting CASCADE;

-- bc_alternate_item_group
CREATE TABLE bc_alternate_item_group (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    alt_item_group_cd varchar NOT NULL,
    alt_item_group_name varchar NOT NULL,
    class varchar NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_bc_alternate_item_group PRIMARY KEY (id),
    CONSTRAINT uq_bc_alternate_item_group_alt_item_group_cd UNIQUE (alt_item_group_cd)
);
-- bc_business_place
CREATE TABLE bc_business_place (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    business_place_code varchar NOT NULL,
    business_place_name varchar NOT NULL,
    is_default boolean NOT NULL DEFAULT false,
    business_reg_no varchar,
    sub_business_no varchar,
    ceo_name varchar,
    business_type varchar,
    business_item varchar,
    addr1 varchar,
    addr2 varchar,
    city varchar,
    state varchar,
    zip_code varchar,
    tel_no varchar,
    use_yn boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_bc_business_place PRIMARY KEY (id),
    CONSTRAINT uq_bc_business_place_business_place_code UNIQUE (business_place_code)
);
-- bc_cart_item
CREATE TABLE bc_cart_item (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    app_user_id bigint,
    cart_no integer NOT NULL,
    seq integer NOT NULL,
    item_id bigint,
    qty numeric NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_bc_cart_item PRIMARY KEY (id),
    CONSTRAINT uq_bc_cart_item_app_user_id_cart_no_seq UNIQUE (app_user_id, cart_no, seq)
);
-- bc_customer
CREATE TABLE bc_customer (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    c_name varchar NOT NULL,
    contact varchar,
    contact2 varchar,
    fax_no varchar,
    email varchar,
    valid_flag varchar,
    terms varchar,
    remarks varchar,
    rep varchar,
    price_level varchar,
    freight_charge varchar,
    addr1 varchar,
    addr2 varchar,
    city varchar,
    state varchar,
    country varchar,
    zip_code varchar,
    ship_addr1 varchar,
    ship_addr2 varchar,
    ship_city varchar,
    ship_state varchar,
    ship_country varchar,
    ship_zip_code varchar,
    phone1 varchar,
    phone2 varchar,
    phone3 varchar,
    upload_flag boolean,
    merge_flag boolean,
    ship_phone varchar,
    ship_fax varchar,
    credit_limit numeric,
    dc_status varchar,
    start_dt date,
    memo2 varchar,
    memo3 varchar,
    ship_name varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    currency_code varchar,
    tax_code_id bigint,
    tax_party_type varchar,
    business_reg_no varchar,
    ceo_name varchar,
    business_type varchar,
    business_item varchar,
    ext_attrs jsonb NOT NULL DEFAULT '{}'::jsonb,
    billing_flow varchar NOT NULL DEFAULT 'SHIP_AND_BILL'::varchar,
    CONSTRAINT pk_bc_customer PRIMARY KEY (id),
    CONSTRAINT uq_bc_customer_c_name UNIQUE (c_name),
    CONSTRAINT ck_bc_customer_billing_flow CHECK (((billing_flow)::text = ANY ((ARRAY['SHIP_AND_BILL'::varchar, 'SHIP_THEN_BILL'::varchar, 'BILL_THEN_SHIP'::varchar])::text[])))
);
-- bc_field_policy
CREATE TABLE bc_field_policy (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    field_key varchar NOT NULL,
    state varchar,
    default_value varchar,
    label_key varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_bc_field_policy PRIMARY KEY (id),
    CONSTRAINT uq_bc_field_policy_field_key UNIQUE (field_key),
    CONSTRAINT ck_bc_field_policy_state CHECK (((state)::text = ANY ((ARRAY['HIDDEN'::varchar, 'OPTIONAL'::varchar, 'REQUIRED'::varchar, 'READONLY'::varchar])::text[])))
);
-- bc_item
CREATE TABLE bc_item (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    item_cd varchar NOT NULL,
    item_name varchar,
    type varchar,
    unit varchar,
    class varchar,
    valid_flag varchar,
    mvg_cost numeric,
    usd_prc numeric,
    onhand_qty numeric,
    item_desc varchar,
    stk_val numeric,
    so_usd_prc numeric,
    upc_code varchar,
    img bytea,
    location varchar,
    reorder_point numeric,
    sales_mvg_cost numeric,
    memo1 varchar,
    memo2 varchar,
    memo3 varchar,
    plating varchar,
    item_grade varchar,
    item_group_cd varchar,
    alternate_item_group_id bigint,
    item_name2 varchar,
    memo4 varchar,
    memo5 varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    taxable boolean NOT NULL DEFAULT true,
    vat_kind varchar NOT NULL DEFAULT 'TAXABLE'::varchar,
    ext_attrs jsonb NOT NULL DEFAULT '{}'::jsonb,
    lot_managed boolean NOT NULL DEFAULT false,
    lot_managed_from date,
    location_managed boolean NOT NULL DEFAULT false,
    show_components boolean NOT NULL DEFAULT true,
    CONSTRAINT pk_bc_item PRIMARY KEY (id),
    CONSTRAINT uq_bc_item_item_cd UNIQUE (item_cd),
    CONSTRAINT ck_bc_item_vat_kind CHECK (((vat_kind)::text = ANY ((ARRAY['TAXABLE'::varchar, 'EXEMPT'::varchar])::text[])))
);
-- bc_label_format
CREATE TABLE bc_label_format (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    label_type varchar NOT NULL,
    output_kind varchar NOT NULL,
    width_mm numeric NOT NULL,
    height_mm numeric NOT NULL,
    dpi integer NOT NULL,
    fields jsonb NOT NULL DEFAULT '[]'::jsonb,
    use_yn boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_bc_label_format PRIMARY KEY (id),
    CONSTRAINT uq_bc_label_format_label_type UNIQUE (label_type),
    CONSTRAINT ck_bc_label_format_fields CHECK ((jsonb_typeof(fields) = 'array'::text)),
    CONSTRAINT ck_bc_label_format_label_type CHECK (((label_type)::text = ANY ((ARRAY['PALLET'::varchar, 'ITEM'::varchar, 'LOT'::varchar, 'LOCATION'::varchar])::text[]))),
    CONSTRAINT ck_bc_label_format_output_kind CHECK (((output_kind)::text = ANY ((ARRAY['ZPL'::varchar, 'PDF'::varchar])::text[]))),
    CONSTRAINT ck_bc_label_format_size CHECK (((width_mm > (0)::numeric) AND (height_mm > (0)::numeric) AND (dpi > 0)))
);
-- bc_location
CREATE TABLE bc_location (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    warehouse_id bigint NOT NULL,
    location_code varchar NOT NULL,
    location_name varchar,
    is_system boolean NOT NULL DEFAULT false,
    use_yn boolean NOT NULL DEFAULT true,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_bc_location PRIMARY KEY (id),
    CONSTRAINT uq_bc_location_warehouse_id_location_code UNIQUE (warehouse_id, location_code),
    CONSTRAINT ck_bc_location_location_code CHECK ((((location_code)::text = '*'::text) OR ((location_code)::text ~ '^[A-Z0-9_-]{1,20}$'::text)))
);
-- bc_purchase_price
CREATE TABLE bc_purchase_price (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    vendor_price varchar NOT NULL,
    item_id bigint,
    purchase_prc numeric NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_bc_purchase_price PRIMARY KEY (id),
    CONSTRAINT uq_bc_purchase_price_vendor_price_item_id UNIQUE (vendor_price, item_id)
);
-- bc_sales_price
CREATE TABLE bc_sales_price (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    price_level varchar NOT NULL,
    item_id bigint,
    sales_prc numeric,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_bc_sales_price PRIMARY KEY (id),
    CONSTRAINT uq_bc_sales_price_price_level_item_id UNIQUE (price_level, item_id)
);
-- bc_tax_area
CREATE TABLE bc_tax_area (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    tax_area_code varchar NOT NULL,
    tax_area_name varchar NOT NULL,
    state_code varchar NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_bc_tax_area PRIMARY KEY (id),
    CONSTRAINT uq_bc_tax_area_tax_area_code UNIQUE (tax_area_code)
);
-- bc_tax_area_rate
CREATE TABLE bc_tax_area_rate (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    tax_area_id bigint NOT NULL,
    effective_from date NOT NULL,
    rate numeric NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_bc_tax_area_rate PRIMARY KEY (id),
    CONSTRAINT uq_bc_tax_area_rate_tax_area_id_effective_from UNIQUE (tax_area_id, effective_from),
    CONSTRAINT ck_bc_tax_area_rate_rate CHECK (((rate >= (0)::numeric) AND (rate < (100)::numeric)))
);
-- bc_tax_code
CREATE TABLE bc_tax_code (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    tax_code varchar NOT NULL,
    tax_kind varchar NOT NULL,
    rate numeric NOT NULL DEFAULT 0,
    tax_area_id bigint,
    price_included boolean NOT NULL DEFAULT false,
    use_yn boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_bc_tax_code PRIMARY KEY (id),
    CONSTRAINT uq_bc_tax_code_tax_code UNIQUE (tax_code),
    CONSTRAINT ck_bc_tax_code_rate CHECK (((rate >= (0)::numeric) AND (rate < (100)::numeric))),
    CONSTRAINT ck_bc_tax_code_tax_kind CHECK (((tax_kind)::text = ANY ((ARRAY['SALES_TAX'::varchar, 'SALES_TAX_EXEMPT'::varchar, 'VAT_STANDARD'::varchar, 'VAT_ZERO'::varchar, 'VAT_EXEMPT'::varchar, 'NONE'::varchar])::text[])))
);
-- bc_vendor
CREATE TABLE bc_vendor (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    v_name varchar NOT NULL,
    contact varchar,
    contact2 varchar,
    fax_no varchar,
    email varchar,
    valid_flag varchar,
    terms varchar,
    remarks varchar,
    addr1 varchar,
    addr2 varchar,
    city varchar,
    state varchar,
    country varchar,
    zip_code varchar,
    ship_addr1 varchar,
    ship_addr2 varchar,
    ship_city varchar,
    ship_state varchar,
    ship_country varchar,
    ship_zip_code varchar,
    phone1 varchar,
    phone2 varchar,
    phone3 varchar,
    vendor_price varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    currency_code varchar,
    tax_code_id bigint,
    tax_party_type varchar,
    business_reg_no varchar,
    ceo_name varchar,
    business_type varchar,
    business_item varchar,
    ext_attrs jsonb NOT NULL DEFAULT '{}'::jsonb,
    CONSTRAINT pk_bc_vendor PRIMARY KEY (id),
    CONSTRAINT uq_bc_vendor_v_name UNIQUE (v_name)
);
-- bc_warehouse
CREATE TABLE bc_warehouse (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    warehouse_code varchar NOT NULL,
    warehouse_name varchar NOT NULL,
    is_default boolean NOT NULL DEFAULT false,
    use_yn boolean NOT NULL DEFAULT true,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    business_place_id bigint NOT NULL,
    warehouse_type varchar NOT NULL DEFAULT 'NORMAL'::varchar,
    CONSTRAINT pk_bc_warehouse PRIMARY KEY (id),
    CONSTRAINT uq_bc_warehouse_warehouse_code UNIQUE (warehouse_code),
    CONSTRAINT ck_bc_warehouse_consignment_not_default CHECK ((((warehouse_type)::text <> 'CONSIGNMENT'::text) OR (NOT is_default))),
    CONSTRAINT ck_bc_warehouse_warehouse_type CHECK (((warehouse_type)::text = ANY ((ARRAY['NORMAL'::varchar, 'CONSIGNMENT'::varchar])::text[])))
);
-- mm_ap_clear
CREATE TABLE mm_ap_clear (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    ap_payment_id bigint,
    seq integer NOT NULL,
    goods_receipt_id bigint,
    cls_dt date NOT NULL,
    cls_amt numeric NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    fx_diff_base_amt numeric NOT NULL DEFAULT 0,
    CONSTRAINT pk_mm_ap_clear PRIMARY KEY (id),
    CONSTRAINT uq_mm_ap_clear_ap_payment_id_goods_receipt_id UNIQUE (ap_payment_id, goods_receipt_id)
);
-- mm_ap_payment
CREATE TABLE mm_ap_payment (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    cls_ap_no varchar NOT NULL,
    vendor_id bigint,
    pay_method varchar NOT NULL,
    cls_dt date NOT NULL,
    ref_no varchar,
    remarks varchar,
    total_amt numeric NOT NULL DEFAULT 0,
    pay_amt numeric NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    currency_code varchar NOT NULL,
    exchange_rate numeric NOT NULL,
    business_place_id bigint NOT NULL,
    ext_attrs jsonb NOT NULL DEFAULT '{}'::jsonb,
    CONSTRAINT pk_mm_ap_payment PRIMARY KEY (id),
    CONSTRAINT uq_mm_ap_payment_cls_ap_no UNIQUE (cls_ap_no),
    CONSTRAINT ck_mm_ap_payment_exchange_rate CHECK ((exchange_rate > (0)::numeric))
);
-- mm_assembly
CREATE TABLE mm_assembly (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    assembly_no varchar NOT NULL,
    assembly_kind varchar NOT NULL,
    assembly_dt date NOT NULL,
    set_item_id bigint NOT NULL,
    qty numeric NOT NULL,
    warehouse_id bigint NOT NULL,
    location_id bigint NOT NULL,
    set_lot_id bigint,
    source_assembly_id bigint,
    status varchar NOT NULL DEFAULT 'OP'::varchar,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_assembly PRIMARY KEY (id),
    CONSTRAINT uq_mm_assembly_assembly_no UNIQUE (assembly_no),
    CONSTRAINT ck_mm_assembly_assembly_kind CHECK (((assembly_kind)::text = ANY ((ARRAY['ASSEMBLE'::varchar, 'DISASSEMBLE'::varchar])::text[]))),
    CONSTRAINT ck_mm_assembly_qty CHECK ((qty > (0)::numeric)),
    CONSTRAINT ck_mm_assembly_source CHECK ((((assembly_kind)::text = 'DISASSEMBLE'::text) = (source_assembly_id IS NOT NULL))),
    CONSTRAINT ck_mm_assembly_status CHECK (((status)::text = ANY ((ARRAY['OP'::varchar, 'VO'::varchar])::text[])))
);
-- mm_assembly_line
CREATE TABLE mm_assembly_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    assembly_id bigint NOT NULL,
    seq integer NOT NULL,
    item_id bigint NOT NULL,
    qty numeric NOT NULL,
    warehouse_id bigint NOT NULL,
    location_id bigint NOT NULL,
    lot_id bigint NOT NULL,
    prc numeric NOT NULL,
    amt numeric NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_assembly_line PRIMARY KEY (id),
    CONSTRAINT uq_mm_assembly_line_assembly_id_seq UNIQUE (assembly_id, seq),
    CONSTRAINT ck_mm_assembly_line_qty CHECK ((qty > (0)::numeric))
);
-- mm_goods_issue
CREATE TABLE mm_goods_issue (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    gi_no varchar NOT NULL,
    dept varchar,
    shop_order varchar,
    gi_dt date,
    requestor varchar,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_goods_issue PRIMARY KEY (id),
    CONSTRAINT uq_mm_goods_issue_gi_no UNIQUE (gi_no)
);
-- mm_goods_issue_line
CREATE TABLE mm_goods_issue_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    goods_issue_id bigint NOT NULL,
    seq integer NOT NULL,
    item_id bigint,
    gi_qty numeric,
    gi_unit varchar,
    gi_prc numeric,
    gi_amt numeric,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_goods_issue_line PRIMARY KEY (id),
    CONSTRAINT uq_mm_goods_issue_line_goods_issue_id_seq UNIQUE (goods_issue_id, seq)
);
-- mm_goods_movement
CREATE TABLE mm_goods_movement (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    document_no varchar NOT NULL,
    document_dt date NOT NULL,
    mov_type varchar NOT NULL,
    item_id bigint NOT NULL,
    qty numeric NOT NULL,
    prc numeric NOT NULL,
    amount numeric NOT NULL,
    ref_key varchar,
    ref_seq integer,
    negative_stock boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    warehouse_id bigint NOT NULL,
    parent_movement_id bigint,
    set_item_id bigint,
    lot_id bigint NOT NULL,
    location_id bigint NOT NULL,
    pallet_id bigint,
    CONSTRAINT pk_mm_goods_movement PRIMARY KEY (id),
    CONSTRAINT uq_mm_goods_movement_document_no UNIQUE (document_no)
);
-- mm_goods_receipt
CREATE TABLE mm_goods_receipt (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    gr_no varchar NOT NULL,
    vendor_id bigint,
    gr_dt date,
    ref_no varchar,
    tot_gr_amt numeric,
    type varchar,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    warehouse_id bigint NOT NULL,
    currency_code varchar NOT NULL,
    exchange_rate numeric NOT NULL,
    supply_amt numeric NOT NULL DEFAULT 0,
    tax_amt numeric NOT NULL DEFAULT 0,
    tot_base_amt numeric NOT NULL DEFAULT 0,
    business_place_id bigint NOT NULL,
    ext_attrs jsonb NOT NULL DEFAULT '{}'::jsonb,
    CONSTRAINT pk_mm_goods_receipt PRIMARY KEY (id),
    CONSTRAINT uq_mm_goods_receipt_gr_no UNIQUE (gr_no),
    CONSTRAINT ck_mm_goods_receipt_exchange_rate CHECK ((exchange_rate > (0)::numeric))
);
-- mm_goods_receipt_line
CREATE TABLE mm_goods_receipt_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    goods_receipt_id bigint NOT NULL,
    seq integer NOT NULL,
    item_id bigint,
    gr_qty numeric,
    gr_prc numeric,
    gr_amt numeric,
    purchase_order_line_id bigint,
    item_name varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    warehouse_id bigint NOT NULL,
    tax_code_id bigint NOT NULL,
    supply_amt numeric NOT NULL DEFAULT 0,
    tax_amt numeric NOT NULL DEFAULT 0,
    deductible boolean NOT NULL DEFAULT true,
    lot_id bigint,
    invoiced_qty numeric NOT NULL DEFAULT 0,
    returned_qty numeric NOT NULL DEFAULT 0,
    location_id bigint NOT NULL,
    pallet_qty numeric,
    CONSTRAINT pk_mm_goods_receipt_line PRIMARY KEY (id),
    CONSTRAINT uq_mm_goods_receipt_line_goods_receipt_id_seq UNIQUE (goods_receipt_id, seq),
    CONSTRAINT ck_mm_goods_receipt_line_lot_id CHECK (((item_id IS NULL) OR (lot_id IS NOT NULL))),
    CONSTRAINT ck_mm_goods_receipt_line_pallet_qty CHECK (((pallet_qty IS NULL) OR (pallet_qty > (0)::numeric)))
);
-- mm_goods_return
CREATE TABLE mm_goods_return (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    ret_no varchar NOT NULL,
    dept varchar,
    ret_dt date,
    requestor varchar,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_goods_return PRIMARY KEY (id),
    CONSTRAINT uq_mm_goods_return_ret_no UNIQUE (ret_no)
);
-- mm_goods_return_line
CREATE TABLE mm_goods_return_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    goods_return_id bigint NOT NULL,
    seq integer NOT NULL,
    item_id bigint,
    ret_qty numeric,
    ret_unit varchar,
    ret_prc numeric,
    ret_amt numeric,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_goods_return_line PRIMARY KEY (id),
    CONSTRAINT uq_mm_goods_return_line_goods_return_id_seq UNIQUE (goods_return_id, seq)
);
-- mm_inventory_setting
CREATE TABLE mm_inventory_setting (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    negative_stock_mode varchar NOT NULL DEFAULT 'DENY'::varchar,
    over_receipt_mode varchar NOT NULL DEFAULT 'DENY'::varchar,
    allow_cost_adjustment_edit boolean NOT NULL DEFAULT false,
    CONSTRAINT pk_mm_inventory_setting PRIMARY KEY (id),
    CONSTRAINT ck_mm_inventory_setting_negative_stock_mode CHECK (((negative_stock_mode)::text = ANY ((ARRAY['ALLOW_IN_MONTH'::varchar, 'DENY'::varchar])::text[]))),
    CONSTRAINT ck_mm_inventory_setting_over_receipt_mode CHECK (((over_receipt_mode)::text = ANY ((ARRAY['DENY'::varchar, 'WARN'::varchar])::text[])))
);
-- mm_label_print
CREATE TABLE mm_label_print (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    label_type varchar NOT NULL,
    ref_id bigint NOT NULL,
    copies integer NOT NULL,
    output_kind varchar NOT NULL,
    printer_name varchar,
    printed_at timestamptz NOT NULL DEFAULT now(),
    printed_by varchar NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_label_print PRIMARY KEY (id),
    CONSTRAINT ck_mm_label_print_copies CHECK ((copies > 0)),
    CONSTRAINT ck_mm_label_print_label_type CHECK (((label_type)::text = ANY ((ARRAY['PALLET'::varchar, 'ITEM'::varchar, 'LOT'::varchar, 'LOCATION'::varchar])::text[]))),
    CONSTRAINT ck_mm_label_print_output_kind CHECK (((output_kind)::text = ANY ((ARRAY['ZPL'::varchar, 'PDF'::varchar])::text[])))
);
-- mm_lot
CREATE TABLE mm_lot (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    item_id bigint NOT NULL,
    lot_no varchar NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    supplier_lot_no varchar,
    mfg_dt date,
    expiry_dt date,
    received_dt date,
    goods_receipt_line_id bigint,
    assembly_id bigint,
    CONSTRAINT pk_mm_lot PRIMARY KEY (id),
    CONSTRAINT uq_mm_lot_item_id_lot_no UNIQUE (item_id, lot_no),
    CONSTRAINT ck_mm_lot_lot_no CHECK ((((lot_no)::text = '*'::text) OR ((lot_no)::text ~ '^[A-Z0-9_-]{1,30}$'::text)))
);
-- mm_lot_link
CREATE TABLE mm_lot_link (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    set_lot_id bigint NOT NULL,
    component_lot_id bigint NOT NULL,
    assembly_id bigint NOT NULL,
    qty numeric NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_lot_link PRIMARY KEY (id),
    CONSTRAINT uq_mm_lot_link_assembly_id_component_lot_id UNIQUE (assembly_id, component_lot_id)
);
-- mm_monthly_inventory
CREATE TABLE mm_monthly_inventory (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    year_month varchar NOT NULL,
    item_id bigint NOT NULL,
    bas_qty numeric NOT NULL DEFAULT 0,
    bas_amt numeric NOT NULL DEFAULT 0,
    rcpt_qty numeric NOT NULL DEFAULT 0,
    rcpt_amt numeric NOT NULL DEFAULT 0,
    issue_qty numeric NOT NULL DEFAULT 0,
    issue_amt numeric NOT NULL DEFAULT 0,
    bal_qty numeric NOT NULL DEFAULT 0,
    bal_amt numeric NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    warehouse_id bigint NOT NULL,
    CONSTRAINT pk_mm_monthly_inventory PRIMARY KEY (id),
    CONSTRAINT uq_mm_monthly_inventory_year_month_item_id_warehouse_id UNIQUE (year_month, item_id, warehouse_id)
);
-- mm_onhand
CREATE TABLE mm_onhand (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    item_id bigint NOT NULL,
    warehouse_id bigint NOT NULL,
    onhand_qty numeric NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    location_id bigint NOT NULL,
    lot_id bigint NOT NULL,
    CONSTRAINT pk_mm_onhand PRIMARY KEY (id),
    CONSTRAINT uq_mm_onhand_item_id_warehouse_id_location_id_lot_id UNIQUE (item_id, warehouse_id, location_id, lot_id)
);
-- mm_pallet
CREATE TABLE mm_pallet (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    pallet_no varchar NOT NULL,
    item_id bigint NOT NULL,
    lot_id bigint NOT NULL,
    warehouse_id bigint NOT NULL,
    location_id bigint NOT NULL,
    qty numeric NOT NULL,
    status varchar NOT NULL DEFAULT 'ACTIVE'::varchar,
    goods_receipt_line_id bigint,
    parent_pallet_id bigint,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_pallet PRIMARY KEY (id),
    CONSTRAINT uq_mm_pallet_pallet_no UNIQUE (pallet_no),
    CONSTRAINT ck_mm_pallet_closed_at_zero CHECK ((((status)::text = 'CLOSED'::text) OR (qty > (0)::numeric))),
    CONSTRAINT ck_mm_pallet_qty CHECK ((qty >= (0)::numeric)),
    CONSTRAINT ck_mm_pallet_status CHECK (((status)::text = ANY ((ARRAY['ACTIVE'::varchar, 'CLOSED'::varchar])::text[])))
);
-- mm_pallet_event
CREATE TABLE mm_pallet_event (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    pallet_id bigint NOT NULL,
    event_type varchar NOT NULL,
    event_dt date NOT NULL,
    qty numeric NOT NULL,
    related_pallet_id bigint,
    ref_key varchar,
    ref_seq integer,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_pallet_event PRIMARY KEY (id),
    CONSTRAINT ck_mm_pallet_event_event_type CHECK (((event_type)::text = ANY ((ARRAY['CREATE'::varchar, 'MOVE'::varchar, 'SHIP'::varchar, 'SPLIT'::varchar, 'MERGE'::varchar, 'ADJUST'::varchar])::text[])))
);
-- mm_purchase_order
CREATE TABLE mm_purchase_order (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    po_no varchar NOT NULL,
    status varchar,
    vendor_id bigint,
    po_dt date,
    tot_po_amt numeric,
    release_dt date,
    confirm_dt date,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    incoterms varchar,
    due_dt date,
    warehouse_id bigint,
    payment_terms varchar,
    buyer varchar,
    revision_no integer NOT NULL DEFAULT 0,
    approved_at timestamptz,
    approved_by varchar,
    closed_at timestamptz,
    closed_by varchar,
    cancelled_at timestamptz,
    cancelled_by varchar,
    currency_code varchar NOT NULL,
    exchange_rate numeric NOT NULL,
    supply_amt numeric NOT NULL DEFAULT 0,
    tax_amt numeric NOT NULL DEFAULT 0,
    tot_base_amt numeric NOT NULL DEFAULT 0,
    business_place_id bigint NOT NULL,
    ext_attrs jsonb NOT NULL DEFAULT '{}'::jsonb,
    CONSTRAINT pk_mm_purchase_order PRIMARY KEY (id),
    CONSTRAINT uq_mm_purchase_order_po_no UNIQUE (po_no),
    CONSTRAINT ck_mm_purchase_order_exchange_rate CHECK ((exchange_rate > (0)::numeric))
);
-- mm_purchase_order_line
CREATE TABLE mm_purchase_order_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    purchase_order_id bigint NOT NULL,
    seq integer NOT NULL,
    item_id bigint,
    po_qty numeric,
    po_prc numeric,
    po_amt numeric,
    receipt_qty numeric,
    item_name varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    gross_amt numeric NOT NULL DEFAULT 0,
    dc_rate numeric NOT NULL DEFAULT 0,
    dc_amt numeric NOT NULL DEFAULT 0,
    due_dt date,
    warehouse_id bigint,
    purchase_request_line_id bigint,
    tax_code_id bigint NOT NULL,
    supply_amt numeric NOT NULL DEFAULT 0,
    tax_amt numeric NOT NULL DEFAULT 0,
    CONSTRAINT pk_mm_purchase_order_line PRIMARY KEY (id),
    CONSTRAINT uq_mm_purchase_order_line_purchase_order_id_seq UNIQUE (purchase_order_id, seq)
);
-- mm_purchase_simulation
CREATE TABLE mm_purchase_simulation (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    ps_no varchar NOT NULL,
    ps_dt date NOT NULL,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_purchase_simulation PRIMARY KEY (id),
    CONSTRAINT uq_mm_purchase_simulation_ps_no UNIQUE (ps_no)
);
-- mm_purchase_simulation_line
CREATE TABLE mm_purchase_simulation_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    purchase_simulation_id bigint,
    seq integer NOT NULL,
    item_id bigint NOT NULL,
    m2_qty numeric,
    m1_qty numeric,
    m0_qty numeric,
    open_so_qty numeric,
    open_po_qty numeric NOT NULL DEFAULT 0,
    rop_qty numeric,
    onhand_qty numeric,
    estimated_po_qty numeric NOT NULL DEFAULT 0,
    order_qty numeric NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_purchase_simulation_line PRIMARY KEY (id),
    CONSTRAINT uq_mm_purchase_simulation_line_purchase_simulation_id_seq UNIQUE (purchase_simulation_id, seq)
);
-- mm_stock_count
CREATE TABLE mm_stock_count (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    ct_no varchar NOT NULL,
    ct_dt date,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    warehouse_id bigint NOT NULL,
    CONSTRAINT pk_mm_stock_count PRIMARY KEY (id),
    CONSTRAINT uq_mm_stock_count_ct_no UNIQUE (ct_no)
);
-- mm_stock_count_line
CREATE TABLE mm_stock_count_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    stock_count_id bigint NOT NULL,
    seq integer NOT NULL,
    item_id bigint,
    old_qty numeric,
    old_amt numeric,
    new_qty numeric,
    new_amt numeric,
    dif_qty numeric,
    dif_amt numeric,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    prc numeric,
    location_id bigint NOT NULL,
    lot_id bigint,
    CONSTRAINT pk_mm_stock_count_line PRIMARY KEY (id),
    CONSTRAINT uq_mm_stock_count_line_stock_count_id_seq UNIQUE (stock_count_id, seq),
    CONSTRAINT ck_mm_stock_count_line_lot_id CHECK (((item_id IS NULL) OR (lot_id IS NOT NULL)))
);
-- mm_stock_transfer
CREATE TABLE mm_stock_transfer (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    transfer_no varchar NOT NULL,
    transfer_dt date NOT NULL,
    from_warehouse_id bigint NOT NULL,
    to_warehouse_id bigint NOT NULL,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    mov_type varchar NOT NULL DEFAULT 'TR'::varchar,
    CONSTRAINT pk_mm_stock_transfer PRIMARY KEY (id),
    CONSTRAINT uq_mm_stock_transfer_transfer_no UNIQUE (transfer_no)
);
-- mm_stock_transfer_line
CREATE TABLE mm_stock_transfer_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    stock_transfer_id bigint NOT NULL,
    seq integer NOT NULL,
    item_id bigint NOT NULL,
    qty numeric NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    prc numeric NOT NULL,
    amt numeric NOT NULL,
    lot_id bigint NOT NULL,
    from_location_id bigint NOT NULL,
    to_location_id bigint NOT NULL,
    pallet_id bigint,
    CONSTRAINT pk_mm_stock_transfer_line PRIMARY KEY (id),
    CONSTRAINT uq_mm_stock_transfer_line_stock_transfer_id_seq UNIQUE (stock_transfer_id, seq)
);
-- mm_supplier_invoice
CREATE TABLE mm_supplier_invoice (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    invoice_no varchar NOT NULL,
    type varchar NOT NULL DEFAULT 'INV'::varchar,
    vendor_id bigint NOT NULL,
    business_place_id bigint NOT NULL,
    ref_no varchar NOT NULL,
    invoice_dt date NOT NULL,
    due_dt date NOT NULL,
    terms varchar,
    currency_code varchar NOT NULL,
    exchange_rate numeric NOT NULL,
    supply_amt numeric NOT NULL DEFAULT 0,
    tax_amt numeric NOT NULL DEFAULT 0,
    tot_amt numeric NOT NULL DEFAULT 0,
    tot_base_amt numeric NOT NULL DEFAULT 0,
    cls_amt numeric NOT NULL DEFAULT 0,
    bal_amt numeric NOT NULL DEFAULT 0,
    status varchar NOT NULL DEFAULT 'OP'::varchar,
    tax_invoice_received boolean NOT NULL DEFAULT false,
    vendor_return_id bigint,
    remarks varchar,
    ext_attrs jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_supplier_invoice PRIMARY KEY (id),
    CONSTRAINT uq_mm_supplier_invoice_invoice_no UNIQUE (invoice_no),
    CONSTRAINT ck_mm_supplier_invoice_exchange_rate CHECK ((exchange_rate > (0)::numeric)),
    CONSTRAINT ck_mm_supplier_invoice_status CHECK (((status)::text = ANY ((ARRAY['OP'::varchar, 'PA'::varchar, 'CL'::varchar, 'VO'::varchar])::text[]))),
    CONSTRAINT ck_mm_supplier_invoice_type CHECK (((type)::text = ANY ((ARRAY['INV'::varchar, 'DM'::varchar])::text[])))
);
-- mm_supplier_invoice_line
CREATE TABLE mm_supplier_invoice_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    supplier_invoice_id bigint NOT NULL,
    seq integer NOT NULL,
    goods_receipt_line_id bigint,
    vendor_return_line_id bigint,
    item_id bigint NOT NULL,
    qty numeric NOT NULL,
    prc numeric NOT NULL,
    tax_code_id bigint NOT NULL,
    supply_amt numeric NOT NULL DEFAULT 0,
    tax_amt numeric NOT NULL DEFAULT 0,
    deductible boolean NOT NULL DEFAULT true,
    pv_amt numeric NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_mm_supplier_invoice_line PRIMARY KEY (id),
    CONSTRAINT uq_mm_supplier_invoice_line_supplier_invoice_id_seq UNIQUE (supplier_invoice_id, seq)
);
-- mm_unplanned_receipt
CREATE TABLE mm_unplanned_receipt (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    ur_no varchar NOT NULL,
    dept varchar,
    ur_dt date,
    requestor varchar,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    warehouse_id bigint NOT NULL,
    CONSTRAINT pk_mm_unplanned_receipt PRIMARY KEY (id),
    CONSTRAINT uq_mm_unplanned_receipt_ur_no UNIQUE (ur_no)
);
-- mm_unplanned_receipt_line
CREATE TABLE mm_unplanned_receipt_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    unplanned_receipt_id bigint NOT NULL,
    seq integer NOT NULL,
    item_id bigint,
    ur_qty numeric,
    ur_amt numeric,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    warehouse_id bigint NOT NULL,
    location_id bigint NOT NULL,
    lot_id bigint,
    CONSTRAINT pk_mm_unplanned_receipt_line PRIMARY KEY (id),
    CONSTRAINT uq_mm_unplanned_receipt_line_unplanned_receipt_id_seq UNIQUE (unplanned_receipt_id, seq),
    CONSTRAINT ck_mm_unplanned_receipt_line_lot_id CHECK (((item_id IS NULL) OR (lot_id IS NOT NULL)))
);
-- sd_ar_clear
CREATE TABLE sd_ar_clear (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    ar_receipt_id bigint,
    seq integer NOT NULL,
    sales_invoice_id bigint,
    cls_dt date NOT NULL,
    cls_amt numeric NOT NULL DEFAULT 0,
    dc_amt numeric NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    fx_diff_base_amt numeric NOT NULL DEFAULT 0,
    CONSTRAINT pk_sd_ar_clear PRIMARY KEY (id),
    CONSTRAINT uq_sd_ar_clear_ar_receipt_id_sales_invoice_id UNIQUE (ar_receipt_id, sales_invoice_id)
);
-- sd_ar_receipt
CREATE TABLE sd_ar_receipt (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    cls_ar_no varchar NOT NULL,
    customer_id bigint,
    total_amt numeric NOT NULL DEFAULT 0,
    cls_dt date NOT NULL,
    pay_method varchar NOT NULL,
    remarks varchar,
    ref_no varchar,
    dc_amt numeric NOT NULL DEFAULT 0,
    receive_amt numeric NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    currency_code varchar NOT NULL,
    exchange_rate numeric NOT NULL,
    business_place_id bigint NOT NULL,
    ext_attrs jsonb NOT NULL DEFAULT '{}'::jsonb,
    CONSTRAINT pk_sd_ar_receipt PRIMARY KEY (id),
    CONSTRAINT uq_sd_ar_receipt_cls_ar_no UNIQUE (cls_ar_no),
    CONSTRAINT ck_sd_ar_receipt_exchange_rate CHECK ((exchange_rate > (0)::numeric))
);
-- sd_bom
CREATE TABLE sd_bom (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    parent_item_id bigint NOT NULL,
    seq integer NOT NULL,
    child_item_id bigint NOT NULL,
    child_qty numeric NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sd_bom PRIMARY KEY (id),
    CONSTRAINT uq_sd_bom_parent_item_id_child_item_id UNIQUE (parent_item_id, child_item_id) DEFERRABLE INITIALLY DEFERRED,
    CONSTRAINT uq_sd_bom_parent_item_id_seq UNIQUE (parent_item_id, seq),
    CONSTRAINT ck_sd_bom_child_qty CHECK ((child_qty > (0)::numeric)),
    CONSTRAINT ck_sd_bom_not_self CHECK ((parent_item_id <> child_item_id))
);
-- sd_cm_apply
CREATE TABLE sd_cm_apply (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    sales_invoice_id bigint,
    total_amt numeric NOT NULL DEFAULT 0,
    cls_dt date NOT NULL,
    apply_flag varchar NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sd_cm_apply PRIMARY KEY (id),
    CONSTRAINT uq_sd_cm_apply_sales_invoice_id_apply_flag UNIQUE (sales_invoice_id, apply_flag)
);
-- sd_cm_clear
CREATE TABLE sd_cm_clear (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    cm_apply_id bigint,
    credit_memo_id bigint NOT NULL,
    cls_dt date NOT NULL,
    cls_amt numeric NOT NULL,
    credit_amt numeric NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    fx_diff_base_amt numeric NOT NULL DEFAULT 0,
    CONSTRAINT pk_sd_cm_clear PRIMARY KEY (id),
    CONSTRAINT uq_sd_cm_clear_cm_apply_id_credit_memo_id UNIQUE (cm_apply_id, credit_memo_id)
);
-- sd_customer_opening_balance
CREATE TABLE sd_customer_opening_balance (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    customer_id bigint,
    type varchar,
    bal_amt numeric,
    amt numeric,
    dn_dt date,
    due_dt date,
    no varchar NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sd_customer_opening_balance PRIMARY KEY (id),
    CONSTRAINT uq_sd_customer_opening_balance_no UNIQUE (no)
);
-- sd_customer_tax_exemption
CREATE TABLE sd_customer_tax_exemption (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    customer_id bigint NOT NULL,
    certificate_no varchar NOT NULL,
    state_code varchar NOT NULL,
    valid_to date,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sd_customer_tax_exemption PRIMARY KEY (id)
);
-- sd_discount_rate
CREATE TABLE sd_discount_rate (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    discount_code varchar NOT NULL,
    rate numeric NOT NULL,
    sort_order integer,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sd_discount_rate PRIMARY KEY (id),
    CONSTRAINT uq_sd_discount_rate_discount_code UNIQUE (discount_code)
);
-- sd_mrp_part
CREATE TABLE sd_mrp_part (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    mrp_run_id bigint,
    seq integer NOT NULL,
    item_id bigint,
    item_qty numeric,
    item_unit varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sd_mrp_part PRIMARY KEY (id),
    CONSTRAINT uq_sd_mrp_part_mrp_run_id_seq UNIQUE (mrp_run_id, seq)
);
-- sd_mrp_product
CREATE TABLE sd_mrp_product (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    mrp_run_id bigint,
    seq integer NOT NULL,
    item_id bigint,
    item_qty numeric,
    item_unit varchar,
    sales_order_line_id bigint,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sd_mrp_product PRIMARY KEY (id),
    CONSTRAINT uq_sd_mrp_product_mrp_run_id_seq UNIQUE (mrp_run_id, seq)
);
-- sd_mrp_run
CREATE TABLE sd_mrp_run (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    mrp_no varchar NOT NULL,
    create_dt timestamptz,
    execute_dt timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sd_mrp_run PRIMARY KEY (id),
    CONSTRAINT uq_sd_mrp_run_mrp_no UNIQUE (mrp_no)
);
-- sd_production_result
CREATE TABLE sd_production_result (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    prod_no varchar NOT NULL,
    prod_dt date,
    sales_order_id bigint,
    remarks varchar,
    shop_order varchar,
    requestor varchar,
    dept varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sd_production_result PRIMARY KEY (id),
    CONSTRAINT uq_sd_production_result_prod_no UNIQUE (prod_no)
);
-- sd_production_result_line
CREATE TABLE sd_production_result_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    production_result_id bigint,
    seq integer NOT NULL,
    item_id bigint,
    prod_qty numeric,
    prod_unit varchar,
    prod_prc numeric,
    prod_amt numeric,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sd_production_result_line PRIMARY KEY (id),
    CONSTRAINT uq_sd_production_result_line_production_result_id_seq UNIQUE (production_result_id, seq)
);
-- sd_sales_invoice
CREATE TABLE sd_sales_invoice (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    dn_no varchar NOT NULL,
    customer_id bigint,
    sales_order_id bigint,
    dn_dt date,
    ship_dt date,
    due_dt date,
    tot_dn_amt numeric,
    remarks varchar,
    bal_amt numeric,
    terms varchar,
    type varchar,
    rep varchar,
    ship_via varchar,
    freight_charge varchar,
    ship_addr1 varchar,
    ship_addr2 varchar,
    ship_city varchar,
    ship_state varchar,
    ship_country varchar,
    ship_zip_code varchar,
    status varchar,
    ship_phone varchar,
    ship_fax varchar,
    cm_reason01 boolean,
    cm_reason02 boolean,
    cm_reason03 boolean,
    cm_reason04 boolean,
    cm_reason05 boolean,
    cm_reason06 boolean,
    cm_reason07 boolean,
    cm_reason08 boolean,
    ship_name varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    warehouse_id bigint NOT NULL,
    currency_code varchar NOT NULL,
    exchange_rate numeric NOT NULL,
    supply_amt numeric NOT NULL DEFAULT 0,
    tax_amt numeric NOT NULL DEFAULT 0,
    tot_base_amt numeric NOT NULL DEFAULT 0,
    tax_exemption_cert_no varchar,
    business_place_id bigint NOT NULL,
    ext_attrs jsonb NOT NULL DEFAULT '{}'::jsonb,
    billing_flow varchar NOT NULL DEFAULT 'SHIP_AND_BILL'::varchar,
    CONSTRAINT pk_sd_sales_invoice PRIMARY KEY (id),
    CONSTRAINT uq_sd_sales_invoice_dn_no UNIQUE (dn_no),
    CONSTRAINT ck_sd_sales_invoice_billing_flow CHECK (((billing_flow)::text = ANY ((ARRAY['SHIP_AND_BILL'::varchar, 'SHIP_THEN_BILL'::varchar, 'BILL_THEN_SHIP'::varchar])::text[]))),
    CONSTRAINT ck_sd_sales_invoice_exchange_rate CHECK ((exchange_rate > (0)::numeric))
);
-- sd_sales_invoice_line
CREATE TABLE sd_sales_invoice_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    sales_invoice_id bigint NOT NULL,
    seq integer NOT NULL,
    item_id bigint,
    dn_qty numeric,
    dn_prc numeric,
    dn_amt numeric,
    sales_order_line_id bigint,
    item_name varchar,
    dc_cd varchar,
    dc_rate numeric,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    warehouse_id bigint NOT NULL,
    shipment_line_id bigint,
    tax_code_id bigint NOT NULL,
    supply_amt numeric NOT NULL DEFAULT 0,
    tax_amt numeric NOT NULL DEFAULT 0,
    restock boolean NOT NULL DEFAULT true,
    shipped_qty numeric NOT NULL DEFAULT 0,
    cancelled_qty numeric NOT NULL DEFAULT 0,
    lot_id bigint,
    cancelled_invoice_line_id bigint,
    location_id bigint NOT NULL,
    CONSTRAINT pk_sd_sales_invoice_line PRIMARY KEY (id),
    CONSTRAINT uq_sd_sales_invoice_line_sales_invoice_id_seq UNIQUE (sales_invoice_id, seq),
    CONSTRAINT ck_sd_sales_invoice_line_lot_id CHECK (((item_id IS NULL) OR (lot_id IS NOT NULL)))
);
-- sd_sales_order
CREATE TABLE sd_sales_order (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    so_no varchar NOT NULL,
    status varchar,
    customer_id bigint,
    so_dt date,
    exp_ship_dt date,
    tot_so_amt numeric,
    release_dt date,
    confirm_dt date,
    remarks varchar,
    due_dt date,
    rep varchar,
    terms varchar,
    ship_via varchar,
    freight_charge varchar,
    ship_addr1 varchar,
    ship_addr2 varchar,
    ship_city varchar,
    ship_state varchar,
    ship_country varchar,
    ship_zip_code varchar,
    upload_flag boolean,
    merge_flag boolean,
    src_no varchar,
    ship_phone varchar,
    ship_fax varchar,
    ship_name varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    currency_code varchar NOT NULL,
    exchange_rate numeric NOT NULL,
    supply_amt numeric NOT NULL DEFAULT 0,
    tax_amt numeric NOT NULL DEFAULT 0,
    tot_base_amt numeric NOT NULL DEFAULT 0,
    business_place_id bigint NOT NULL,
    ext_attrs jsonb NOT NULL DEFAULT '{}'::jsonb,
    billing_flow varchar NOT NULL DEFAULT 'SHIP_AND_BILL'::varchar,
    CONSTRAINT pk_sd_sales_order PRIMARY KEY (id),
    CONSTRAINT uq_sd_sales_order_so_no UNIQUE (so_no),
    CONSTRAINT ck_sd_sales_order_billing_flow CHECK (((billing_flow)::text = ANY ((ARRAY['SHIP_AND_BILL'::varchar, 'SHIP_THEN_BILL'::varchar, 'BILL_THEN_SHIP'::varchar])::text[]))),
    CONSTRAINT ck_sd_sales_order_exchange_rate CHECK ((exchange_rate > (0)::numeric))
);
-- sd_sales_order_line
CREATE TABLE sd_sales_order_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    sales_order_id bigint NOT NULL,
    seq integer NOT NULL,
    item_id bigint,
    so_qty numeric,
    so_prc numeric,
    so_amt numeric,
    dn_qty numeric,
    item_name varchar,
    dc_cd varchar,
    dc_rate numeric,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    ship_qty numeric NOT NULL DEFAULT 0,
    tax_code_id bigint NOT NULL,
    supply_amt numeric NOT NULL DEFAULT 0,
    tax_amt numeric NOT NULL DEFAULT 0,
    CONSTRAINT pk_sd_sales_order_line PRIMARY KEY (id),
    CONSTRAINT uq_sd_sales_order_line_sales_order_id_seq UNIQUE (sales_order_id, seq)
);
-- sd_shipment
CREATE TABLE sd_shipment (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    ship_no varchar NOT NULL,
    customer_id bigint NOT NULL,
    sales_order_id bigint,
    ship_dt date NOT NULL,
    warehouse_id bigint NOT NULL,
    currency_code varchar NOT NULL,
    exchange_rate numeric NOT NULL,
    status varchar NOT NULL DEFAULT 'OP'::varchar,
    ship_via varchar,
    ship_name varchar,
    ship_addr1 varchar,
    ship_addr2 varchar,
    ship_city varchar,
    ship_state varchar,
    ship_country varchar,
    ship_zip_code varchar,
    ship_phone varchar,
    remarks varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    business_place_id bigint NOT NULL,
    ext_attrs jsonb NOT NULL DEFAULT '{}'::jsonb,
    billing_flow varchar NOT NULL DEFAULT 'SHIP_AND_BILL'::varchar,
    sales_invoice_id bigint,
    CONSTRAINT pk_sd_shipment PRIMARY KEY (id),
    CONSTRAINT uq_sd_shipment_ship_no UNIQUE (ship_no),
    CONSTRAINT ck_sd_shipment_billing_flow CHECK (((billing_flow)::text = ANY ((ARRAY['SHIP_AND_BILL'::varchar, 'SHIP_THEN_BILL'::varchar, 'BILL_THEN_SHIP'::varchar])::text[]))),
    CONSTRAINT ck_sd_shipment_status CHECK (((status)::text = ANY ((ARRAY['OP'::varchar, 'PB'::varchar, 'BL'::varchar, 'VO'::varchar])::text[])))
);
-- sd_shipment_line
CREATE TABLE sd_shipment_line (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    shipment_id bigint NOT NULL,
    seq integer NOT NULL,
    item_id bigint NOT NULL,
    item_name varchar,
    warehouse_id bigint NOT NULL,
    ship_qty numeric NOT NULL,
    ship_prc numeric NOT NULL,
    dc_cd varchar,
    dc_rate numeric,
    billed_qty numeric NOT NULL DEFAULT 0,
    sales_order_line_id bigint,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    tax_code_id bigint NOT NULL,
    lot_id bigint NOT NULL,
    sales_invoice_line_id bigint,
    location_id bigint NOT NULL,
    pallet_id bigint,
    CONSTRAINT pk_sd_shipment_line PRIMARY KEY (id),
    CONSTRAINT uq_sd_shipment_line_shipment_id_seq UNIQUE (shipment_id, seq)
);
-- sys_decimal_setting
CREATE TABLE sys_decimal_setting (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    module varchar NOT NULL,
    qty_decimals integer NOT NULL,
    rounding_mode varchar NOT NULL DEFAULT 'HALF_UP'::varchar,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sys_decimal_setting PRIMARY KEY (id),
    CONSTRAINT uq_sys_decimal_setting_module UNIQUE (module),
    CONSTRAINT ck_sys_decimal_setting_module CHECK (((module)::text = ANY ((ARRAY['MM'::varchar, 'SD'::varchar])::text[]))),
    CONSTRAINT ck_sys_decimal_setting_qty_decimals CHECK (((qty_decimals >= 0) AND (qty_decimals <= 4))),
    CONSTRAINT ck_sys_decimal_setting_rounding_mode CHECK (((rounding_mode)::text = ANY ((ARRAY['HALF_UP'::varchar, 'DOWN'::varchar])::text[])))
);
-- sys_document_number
CREATE TABLE sys_document_number (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    trans_type varchar NOT NULL,
    trans_no varchar NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    period varchar NOT NULL,
    CONSTRAINT pk_sys_document_number PRIMARY KEY (id),
    CONSTRAINT uq_sys_document_number_trans_type_period UNIQUE (trans_type, period)
);
-- sys_ui_setting
CREATE TABLE sys_ui_setting (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    company_id bigint DEFAULT sys_default_company_id(),
    screen_code varchar NOT NULL,
    default_rows integer NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by varchar NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    updated_by varchar NOT NULL,
    CONSTRAINT pk_sys_ui_setting PRIMARY KEY (id),
    CONSTRAINT uq_sys_ui_setting_screen_code UNIQUE (screen_code)
);

-- 2c. Put the system rows back with their ids and the company
INSERT INTO sys_decimal_setting (id, module, qty_decimals, rounding_mode, created_at, created_by, updated_at, updated_by, company_id) SELECT id, module, qty_decimals, rounding_mode, created_at, created_by, updated_at, updated_by, sys_default_company_id() FROM keep_sys_decimal_setting;
SELECT setval(pg_get_serial_sequence('sys_decimal_setting', 'id'), max(id)) FROM sys_decimal_setting HAVING max(id) IS NOT NULL;
INSERT INTO mm_inventory_setting (id, created_at, created_by, updated_at, updated_by, negative_stock_mode, over_receipt_mode, allow_cost_adjustment_edit, company_id) SELECT id, created_at, created_by, updated_at, updated_by, negative_stock_mode, over_receipt_mode, allow_cost_adjustment_edit, sys_default_company_id() FROM keep_mm_inventory_setting;
SELECT setval(pg_get_serial_sequence('mm_inventory_setting', 'id'), max(id)) FROM mm_inventory_setting HAVING max(id) IS NOT NULL;
INSERT INTO bc_label_format (id, label_type, output_kind, width_mm, height_mm, dpi, fields, use_yn, created_at, created_by, updated_at, updated_by, company_id) SELECT id, label_type, output_kind, width_mm, height_mm, dpi, fields, use_yn, created_at, created_by, updated_at, updated_by, sys_default_company_id() FROM keep_bc_label_format;
SELECT setval(pg_get_serial_sequence('bc_label_format', 'id'), max(id)) FROM bc_label_format HAVING max(id) IS NOT NULL;
INSERT INTO bc_field_policy (id, field_key, state, default_value, label_key, created_at, created_by, updated_at, updated_by, company_id) SELECT id, field_key, state, default_value, label_key, created_at, created_by, updated_at, updated_by, sys_default_company_id() FROM keep_bc_field_policy;
SELECT setval(pg_get_serial_sequence('bc_field_policy', 'id'), max(id)) FROM bc_field_policy HAVING max(id) IS NOT NULL;
INSERT INTO sys_ui_setting (id, screen_code, default_rows, created_at, created_by, updated_at, updated_by, company_id) SELECT id, screen_code, default_rows, created_at, created_by, updated_at, updated_by, sys_default_company_id() FROM keep_sys_ui_setting;
SELECT setval(pg_get_serial_sequence('sys_ui_setting', 'id'), max(id)) FROM sys_ui_setting HAVING max(id) IS NOT NULL;
INSERT INTO sys_document_number (id, trans_type, trans_no, created_at, created_by, updated_at, updated_by, period, company_id) SELECT id, trans_type, trans_no, created_at, created_by, updated_at, updated_by, period, sys_default_company_id() FROM keep_sys_document_number;
SELECT setval(pg_get_serial_sequence('sys_document_number', 'id'), max(id)) FROM sys_document_number HAVING max(id) IS NOT NULL;
INSERT INTO bc_tax_area (id, tax_area_code, tax_area_name, state_code, created_at, created_by, updated_at, updated_by, company_id) SELECT id, tax_area_code, tax_area_name, state_code, created_at, created_by, updated_at, updated_by, sys_default_company_id() FROM keep_bc_tax_area;
SELECT setval(pg_get_serial_sequence('bc_tax_area', 'id'), max(id)) FROM bc_tax_area HAVING max(id) IS NOT NULL;
INSERT INTO bc_tax_area_rate (id, tax_area_id, effective_from, rate, created_at, created_by, updated_at, updated_by, company_id) SELECT id, tax_area_id, effective_from, rate, created_at, created_by, updated_at, updated_by, sys_default_company_id() FROM keep_bc_tax_area_rate;
SELECT setval(pg_get_serial_sequence('bc_tax_area_rate', 'id'), max(id)) FROM bc_tax_area_rate HAVING max(id) IS NOT NULL;
INSERT INTO bc_tax_code (id, tax_code, tax_kind, rate, tax_area_id, price_included, use_yn, created_at, created_by, updated_at, updated_by, company_id) SELECT id, tax_code, tax_kind, rate, tax_area_id, price_included, use_yn, created_at, created_by, updated_at, updated_by, sys_default_company_id() FROM keep_bc_tax_code;
SELECT setval(pg_get_serial_sequence('bc_tax_code', 'id'), max(id)) FROM bc_tax_code HAVING max(id) IS NOT NULL;
INSERT INTO bc_business_place (id, business_place_code, business_place_name, is_default, business_reg_no, sub_business_no, ceo_name, business_type, business_item, addr1, addr2, city, state, zip_code, tel_no, use_yn, created_at, created_by, updated_at, updated_by, company_id) SELECT id, business_place_code, business_place_name, is_default, business_reg_no, sub_business_no, ceo_name, business_type, business_item, addr1, addr2, city, state, zip_code, tel_no, use_yn, created_at, created_by, updated_at, updated_by, sys_default_company_id() FROM keep_bc_business_place;
SELECT setval(pg_get_serial_sequence('bc_business_place', 'id'), max(id)) FROM bc_business_place HAVING max(id) IS NOT NULL;
INSERT INTO bc_warehouse (id, warehouse_code, warehouse_name, is_default, use_yn, remarks, created_at, created_by, updated_at, updated_by, business_place_id, warehouse_type, company_id) SELECT id, warehouse_code, warehouse_name, is_default, use_yn, remarks, created_at, created_by, updated_at, updated_by, business_place_id, warehouse_type, sys_default_company_id() FROM keep_bc_warehouse;
SELECT setval(pg_get_serial_sequence('bc_warehouse', 'id'), max(id)) FROM bc_warehouse HAVING max(id) IS NOT NULL;
INSERT INTO bc_location (id, warehouse_id, location_code, location_name, is_system, use_yn, remarks, created_at, created_by, updated_at, updated_by, company_id) SELECT id, warehouse_id, location_code, location_name, is_system, use_yn, remarks, created_at, created_by, updated_at, updated_by, sys_default_company_id() FROM keep_bc_location;
SELECT setval(pg_get_serial_sequence('bc_location', 'id'), max(id)) FROM bc_location HAVING max(id) IS NOT NULL;

-- 2d. Foreign keys, indexes and company keys of the recreated tables
ALTER TABLE bc_alternate_item_group ADD CONSTRAINT fk_bc_alternate_item_group_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE bc_alternate_item_group ADD CONSTRAINT uq_bc_alternate_item_group_company_id_alt_item_group_cd UNIQUE (company_id, alt_item_group_cd);
ALTER TABLE bc_business_place ADD CONSTRAINT fk_bc_business_place_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE UNIQUE INDEX uq_bc_business_place_single_default ON bc_business_place USING btree (is_default) WHERE is_default;
ALTER TABLE bc_business_place ADD CONSTRAINT uq_bc_business_place_company_id_business_place_code UNIQUE (company_id, business_place_code);
CREATE UNIQUE INDEX ux_bc_business_place_company_id_is_default ON bc_business_place (company_id, is_default) WHERE is_default;
ALTER TABLE bc_cart_item ADD CONSTRAINT fk_bc_cart_item_app_user_id FOREIGN KEY (app_user_id) REFERENCES sys_app_user(id);
ALTER TABLE bc_cart_item ADD CONSTRAINT fk_bc_cart_item_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE bc_cart_item ADD CONSTRAINT fk_bc_cart_item_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_bc_cart_item_item_id ON bc_cart_item USING btree (item_id);
CREATE INDEX ix_bc_cart_item_company_id ON bc_cart_item (company_id);
ALTER TABLE bc_customer ADD CONSTRAINT fk_bc_customer_tax_code_id FOREIGN KEY (tax_code_id) REFERENCES bc_tax_code(id);
ALTER TABLE bc_customer ADD CONSTRAINT fk_bc_customer_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_bc_customer_tax_code_id ON bc_customer USING btree (tax_code_id);
ALTER TABLE bc_customer ADD CONSTRAINT uq_bc_customer_company_id_c_name UNIQUE (company_id, c_name);
ALTER TABLE bc_field_policy ADD CONSTRAINT fk_bc_field_policy_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE bc_field_policy ADD CONSTRAINT uq_bc_field_policy_company_id_field_key UNIQUE (company_id, field_key);
ALTER TABLE bc_item ADD CONSTRAINT fk_bc_item_alternate_item_group_id FOREIGN KEY (alternate_item_group_id) REFERENCES bc_alternate_item_group(id);
ALTER TABLE bc_item ADD CONSTRAINT fk_bc_item_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_bc_item_alternate_item_group_id ON bc_item USING btree (alternate_item_group_id);
CREATE UNIQUE INDEX uq_bc_item_upc_code ON bc_item USING btree (upc_code) WHERE (upc_code IS NOT NULL);
ALTER TABLE bc_item ADD CONSTRAINT uq_bc_item_company_id_item_cd UNIQUE (company_id, item_cd);
CREATE UNIQUE INDEX ux_bc_item_company_id_upc_code ON bc_item (company_id, upc_code) WHERE (upc_code IS NOT NULL);
ALTER TABLE bc_label_format ADD CONSTRAINT fk_bc_label_format_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE bc_label_format ADD CONSTRAINT uq_bc_label_format_company_id_label_type UNIQUE (company_id, label_type);
ALTER TABLE bc_location ADD CONSTRAINT fk_bc_location_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE bc_location ADD CONSTRAINT fk_bc_location_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_bc_location_company_id ON bc_location (company_id);
ALTER TABLE bc_purchase_price ADD CONSTRAINT fk_bc_purchase_price_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE bc_purchase_price ADD CONSTRAINT fk_bc_purchase_price_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_bc_purchase_price_item_id ON bc_purchase_price USING btree (item_id);
CREATE INDEX ix_bc_purchase_price_company_id ON bc_purchase_price (company_id);
ALTER TABLE bc_sales_price ADD CONSTRAINT fk_bc_sales_price_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE bc_sales_price ADD CONSTRAINT fk_bc_sales_price_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_bc_sales_price_item_id ON bc_sales_price USING btree (item_id);
CREATE INDEX ix_bc_sales_price_company_id ON bc_sales_price (company_id);
ALTER TABLE bc_tax_area ADD CONSTRAINT fk_bc_tax_area_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE bc_tax_area ADD CONSTRAINT uq_bc_tax_area_company_id_tax_area_code UNIQUE (company_id, tax_area_code);
ALTER TABLE bc_tax_area_rate ADD CONSTRAINT fk_bc_tax_area_rate_tax_area_id FOREIGN KEY (tax_area_id) REFERENCES bc_tax_area(id);
ALTER TABLE bc_tax_area_rate ADD CONSTRAINT fk_bc_tax_area_rate_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_bc_tax_area_rate_company_id ON bc_tax_area_rate (company_id);
ALTER TABLE bc_tax_code ADD CONSTRAINT fk_bc_tax_code_tax_area_id FOREIGN KEY (tax_area_id) REFERENCES bc_tax_area(id);
ALTER TABLE bc_tax_code ADD CONSTRAINT fk_bc_tax_code_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_bc_tax_code_tax_area_id ON bc_tax_code USING btree (tax_area_id);
ALTER TABLE bc_tax_code ADD CONSTRAINT uq_bc_tax_code_company_id_tax_code UNIQUE (company_id, tax_code);
ALTER TABLE bc_vendor ADD CONSTRAINT fk_bc_vendor_tax_code_id FOREIGN KEY (tax_code_id) REFERENCES bc_tax_code(id);
ALTER TABLE bc_vendor ADD CONSTRAINT fk_bc_vendor_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_bc_vendor_tax_code_id ON bc_vendor USING btree (tax_code_id);
ALTER TABLE bc_vendor ADD CONSTRAINT uq_bc_vendor_company_id_v_name UNIQUE (company_id, v_name);
ALTER TABLE bc_warehouse ADD CONSTRAINT fk_bc_warehouse_business_place_id FOREIGN KEY (business_place_id) REFERENCES bc_business_place(id);
ALTER TABLE bc_warehouse ADD CONSTRAINT fk_bc_warehouse_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_bc_warehouse_business_place_id ON bc_warehouse USING btree (business_place_id);
CREATE UNIQUE INDEX uq_bc_warehouse_single_consignment ON bc_warehouse USING btree (warehouse_type) WHERE ((warehouse_type)::text = 'CONSIGNMENT'::text);
CREATE UNIQUE INDEX uq_bc_warehouse_single_default ON bc_warehouse USING btree (is_default) WHERE is_default;
ALTER TABLE bc_warehouse ADD CONSTRAINT uq_bc_warehouse_company_id_warehouse_code UNIQUE (company_id, warehouse_code);
CREATE UNIQUE INDEX ux_bc_warehouse_company_id_warehouse_type ON bc_warehouse (company_id, warehouse_type) WHERE ((warehouse_type)::text = 'CONSIGNMENT'::text);
CREATE UNIQUE INDEX ux_bc_warehouse_company_id_is_default ON bc_warehouse (company_id, is_default) WHERE is_default;
ALTER TABLE mm_ap_clear ADD CONSTRAINT fk_mm_ap_clear_ap_payment_id FOREIGN KEY (ap_payment_id) REFERENCES mm_ap_payment(id);
ALTER TABLE mm_ap_clear ADD CONSTRAINT fk_mm_ap_clear_goods_receipt_id FOREIGN KEY (goods_receipt_id) REFERENCES mm_goods_receipt(id);
ALTER TABLE mm_ap_clear ADD CONSTRAINT fk_mm_ap_clear_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_ap_clear_goods_receipt_id ON mm_ap_clear USING btree (goods_receipt_id);
CREATE INDEX ix_mm_ap_clear_company_id ON mm_ap_clear (company_id);
ALTER TABLE mm_ap_payment ADD CONSTRAINT fk_mm_ap_payment_business_place_id FOREIGN KEY (business_place_id) REFERENCES bc_business_place(id);
ALTER TABLE mm_ap_payment ADD CONSTRAINT fk_mm_ap_payment_vendor_id FOREIGN KEY (vendor_id) REFERENCES bc_vendor(id);
ALTER TABLE mm_ap_payment ADD CONSTRAINT fk_mm_ap_payment_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_ap_payment_business_place_id ON mm_ap_payment USING btree (business_place_id);
CREATE INDEX ix_mm_ap_payment_vendor_id_cls_dt ON mm_ap_payment USING btree (vendor_id, cls_dt);
ALTER TABLE mm_ap_payment ADD CONSTRAINT uq_mm_ap_payment_company_id_cls_ap_no UNIQUE (company_id, cls_ap_no);
ALTER TABLE mm_assembly ADD CONSTRAINT fk_mm_assembly_location_id FOREIGN KEY (location_id) REFERENCES bc_location(id);
ALTER TABLE mm_assembly ADD CONSTRAINT fk_mm_assembly_set_item_id FOREIGN KEY (set_item_id) REFERENCES bc_item(id);
ALTER TABLE mm_assembly ADD CONSTRAINT fk_mm_assembly_set_lot_id FOREIGN KEY (set_lot_id) REFERENCES mm_lot(id);
ALTER TABLE mm_assembly ADD CONSTRAINT fk_mm_assembly_source_assembly_id FOREIGN KEY (source_assembly_id) REFERENCES mm_assembly(id);
ALTER TABLE mm_assembly ADD CONSTRAINT fk_mm_assembly_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_assembly ADD CONSTRAINT fk_mm_assembly_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_assembly_assembly_dt ON mm_assembly USING btree (assembly_dt);
CREATE INDEX ix_mm_assembly_location_id ON mm_assembly USING btree (location_id);
CREATE INDEX ix_mm_assembly_set_item_id ON mm_assembly USING btree (set_item_id);
CREATE INDEX ix_mm_assembly_set_lot_id ON mm_assembly USING btree (set_lot_id);
CREATE INDEX ix_mm_assembly_source_assembly_id ON mm_assembly USING btree (source_assembly_id);
CREATE INDEX ix_mm_assembly_warehouse_id ON mm_assembly USING btree (warehouse_id);
ALTER TABLE mm_assembly ADD CONSTRAINT uq_mm_assembly_company_id_assembly_no UNIQUE (company_id, assembly_no);
ALTER TABLE mm_assembly_line ADD CONSTRAINT fk_mm_assembly_line_assembly_id FOREIGN KEY (assembly_id) REFERENCES mm_assembly(id);
ALTER TABLE mm_assembly_line ADD CONSTRAINT fk_mm_assembly_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_assembly_line ADD CONSTRAINT fk_mm_assembly_line_location_id FOREIGN KEY (location_id) REFERENCES bc_location(id);
ALTER TABLE mm_assembly_line ADD CONSTRAINT fk_mm_assembly_line_lot_id FOREIGN KEY (lot_id) REFERENCES mm_lot(id);
ALTER TABLE mm_assembly_line ADD CONSTRAINT fk_mm_assembly_line_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_assembly_line ADD CONSTRAINT fk_mm_assembly_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_assembly_line_item_id ON mm_assembly_line USING btree (item_id);
CREATE INDEX ix_mm_assembly_line_location_id ON mm_assembly_line USING btree (location_id);
CREATE INDEX ix_mm_assembly_line_lot_id ON mm_assembly_line USING btree (lot_id);
CREATE INDEX ix_mm_assembly_line_warehouse_id ON mm_assembly_line USING btree (warehouse_id);
CREATE INDEX ix_mm_assembly_line_company_id ON mm_assembly_line (company_id);
ALTER TABLE mm_goods_issue ADD CONSTRAINT fk_mm_goods_issue_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE mm_goods_issue ADD CONSTRAINT uq_mm_goods_issue_company_id_gi_no UNIQUE (company_id, gi_no);
ALTER TABLE mm_goods_issue_line ADD CONSTRAINT fk_mm_goods_issue_line_goods_issue_id FOREIGN KEY (goods_issue_id) REFERENCES mm_goods_issue(id) ON DELETE CASCADE;
ALTER TABLE mm_goods_issue_line ADD CONSTRAINT fk_mm_goods_issue_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_goods_issue_line ADD CONSTRAINT fk_mm_goods_issue_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_goods_issue_line_item_id ON mm_goods_issue_line USING btree (item_id);
CREATE INDEX ix_mm_goods_issue_line_company_id ON mm_goods_issue_line (company_id);
ALTER TABLE mm_goods_movement ADD CONSTRAINT fk_mm_goods_movement_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_goods_movement ADD CONSTRAINT fk_mm_goods_movement_location_id FOREIGN KEY (location_id) REFERENCES bc_location(id);
ALTER TABLE mm_goods_movement ADD CONSTRAINT fk_mm_goods_movement_lot_id FOREIGN KEY (lot_id) REFERENCES mm_lot(id);
ALTER TABLE mm_goods_movement ADD CONSTRAINT fk_mm_goods_movement_pallet_id FOREIGN KEY (pallet_id) REFERENCES mm_pallet(id);
ALTER TABLE mm_goods_movement ADD CONSTRAINT fk_mm_goods_movement_parent_movement_id FOREIGN KEY (parent_movement_id) REFERENCES mm_goods_movement(id);
ALTER TABLE mm_goods_movement ADD CONSTRAINT fk_mm_goods_movement_set_item_id FOREIGN KEY (set_item_id) REFERENCES bc_item(id);
ALTER TABLE mm_goods_movement ADD CONSTRAINT fk_mm_goods_movement_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_goods_movement ADD CONSTRAINT fk_mm_goods_movement_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_goods_movement_item_id_warehouse_id_document_dt ON mm_goods_movement USING btree (item_id, warehouse_id, document_dt);
CREATE INDEX ix_mm_goods_movement_item_id_warehouse_id_location_id_lot_id_do ON mm_goods_movement USING btree (item_id, warehouse_id, location_id, lot_id, document_dt);
CREATE INDEX ix_mm_goods_movement_location_id ON mm_goods_movement USING btree (location_id);
CREATE INDEX ix_mm_goods_movement_lot_id ON mm_goods_movement USING btree (lot_id);
CREATE INDEX ix_mm_goods_movement_pallet_id ON mm_goods_movement USING btree (pallet_id);
CREATE INDEX ix_mm_goods_movement_parent_movement_id ON mm_goods_movement USING btree (parent_movement_id);
CREATE INDEX ix_mm_goods_movement_ref_key_ref_seq ON mm_goods_movement USING btree (ref_key, ref_seq);
CREATE INDEX ix_mm_goods_movement_set_item_id ON mm_goods_movement USING btree (set_item_id);
CREATE INDEX ix_mm_goods_movement_warehouse_id ON mm_goods_movement USING btree (warehouse_id);
ALTER TABLE mm_goods_movement ADD CONSTRAINT uq_mm_goods_movement_company_id_document_no UNIQUE (company_id, document_no);
ALTER TABLE mm_goods_receipt ADD CONSTRAINT fk_mm_goods_receipt_business_place_id FOREIGN KEY (business_place_id) REFERENCES bc_business_place(id);
ALTER TABLE mm_goods_receipt ADD CONSTRAINT fk_mm_goods_receipt_vendor_id FOREIGN KEY (vendor_id) REFERENCES bc_vendor(id);
ALTER TABLE mm_goods_receipt ADD CONSTRAINT fk_mm_goods_receipt_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_goods_receipt ADD CONSTRAINT fk_mm_goods_receipt_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_goods_receipt_business_place_id ON mm_goods_receipt USING btree (business_place_id);
CREATE INDEX ix_mm_goods_receipt_vendor_id ON mm_goods_receipt USING btree (vendor_id);
CREATE INDEX ix_mm_goods_receipt_warehouse_id ON mm_goods_receipt USING btree (warehouse_id);
ALTER TABLE mm_goods_receipt ADD CONSTRAINT uq_mm_goods_receipt_company_id_gr_no UNIQUE (company_id, gr_no);
ALTER TABLE mm_goods_receipt_line ADD CONSTRAINT fk_mm_goods_receipt_line_goods_receipt_id FOREIGN KEY (goods_receipt_id) REFERENCES mm_goods_receipt(id) ON DELETE CASCADE;
ALTER TABLE mm_goods_receipt_line ADD CONSTRAINT fk_mm_goods_receipt_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_goods_receipt_line ADD CONSTRAINT fk_mm_goods_receipt_line_location_id FOREIGN KEY (location_id) REFERENCES bc_location(id);
ALTER TABLE mm_goods_receipt_line ADD CONSTRAINT fk_mm_goods_receipt_line_lot_id FOREIGN KEY (lot_id) REFERENCES mm_lot(id);
ALTER TABLE mm_goods_receipt_line ADD CONSTRAINT fk_mm_goods_receipt_line_purchase_order_line_id FOREIGN KEY (purchase_order_line_id) REFERENCES mm_purchase_order_line(id);
ALTER TABLE mm_goods_receipt_line ADD CONSTRAINT fk_mm_goods_receipt_line_tax_code_id FOREIGN KEY (tax_code_id) REFERENCES bc_tax_code(id);
ALTER TABLE mm_goods_receipt_line ADD CONSTRAINT fk_mm_goods_receipt_line_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_goods_receipt_line ADD CONSTRAINT fk_mm_goods_receipt_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_goods_receipt_line_item_id ON mm_goods_receipt_line USING btree (item_id);
CREATE INDEX ix_mm_goods_receipt_line_location_id ON mm_goods_receipt_line USING btree (location_id);
CREATE INDEX ix_mm_goods_receipt_line_lot_id ON mm_goods_receipt_line USING btree (lot_id);
CREATE INDEX ix_mm_goods_receipt_line_purchase_order_line_id ON mm_goods_receipt_line USING btree (purchase_order_line_id);
CREATE INDEX ix_mm_goods_receipt_line_tax_code_id ON mm_goods_receipt_line USING btree (tax_code_id);
CREATE INDEX ix_mm_goods_receipt_line_warehouse_id ON mm_goods_receipt_line USING btree (warehouse_id);
CREATE INDEX ix_mm_goods_receipt_line_company_id ON mm_goods_receipt_line (company_id);
ALTER TABLE mm_goods_return ADD CONSTRAINT fk_mm_goods_return_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE mm_goods_return ADD CONSTRAINT uq_mm_goods_return_company_id_ret_no UNIQUE (company_id, ret_no);
ALTER TABLE mm_goods_return_line ADD CONSTRAINT fk_mm_goods_return_line_goods_return_id FOREIGN KEY (goods_return_id) REFERENCES mm_goods_return(id) ON DELETE CASCADE;
ALTER TABLE mm_goods_return_line ADD CONSTRAINT fk_mm_goods_return_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_goods_return_line ADD CONSTRAINT fk_mm_goods_return_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_goods_return_line_item_id ON mm_goods_return_line USING btree (item_id);
CREATE INDEX ix_mm_goods_return_line_company_id ON mm_goods_return_line (company_id);
ALTER TABLE mm_inventory_setting ADD CONSTRAINT fk_mm_inventory_setting_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE UNIQUE INDEX uq_mm_inventory_setting_single_row ON mm_inventory_setting USING btree ((true));
CREATE UNIQUE INDEX ux_mm_inventory_setting_company_id ON mm_inventory_setting (company_id);
ALTER TABLE mm_label_print ADD CONSTRAINT fk_mm_label_print_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_label_print_label_type ON mm_label_print USING btree (label_type, ref_id);
CREATE INDEX ix_mm_label_print_company_id ON mm_label_print (company_id);
ALTER TABLE mm_lot ADD CONSTRAINT fk_mm_lot_assembly_id FOREIGN KEY (assembly_id) REFERENCES mm_assembly(id);
ALTER TABLE mm_lot ADD CONSTRAINT fk_mm_lot_goods_receipt_line_id FOREIGN KEY (goods_receipt_line_id) REFERENCES mm_goods_receipt_line(id);
ALTER TABLE mm_lot ADD CONSTRAINT fk_mm_lot_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_lot ADD CONSTRAINT fk_mm_lot_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_lot_assembly_id ON mm_lot USING btree (assembly_id);
CREATE INDEX ix_mm_lot_goods_receipt_line_id ON mm_lot USING btree (goods_receipt_line_id);
CREATE INDEX ix_mm_lot_company_id ON mm_lot (company_id);
ALTER TABLE mm_lot_link ADD CONSTRAINT fk_mm_lot_link_assembly_id FOREIGN KEY (assembly_id) REFERENCES mm_assembly(id);
ALTER TABLE mm_lot_link ADD CONSTRAINT fk_mm_lot_link_component_lot_id FOREIGN KEY (component_lot_id) REFERENCES mm_lot(id);
ALTER TABLE mm_lot_link ADD CONSTRAINT fk_mm_lot_link_set_lot_id FOREIGN KEY (set_lot_id) REFERENCES mm_lot(id);
ALTER TABLE mm_lot_link ADD CONSTRAINT fk_mm_lot_link_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_lot_link_component_lot_id ON mm_lot_link USING btree (component_lot_id);
CREATE INDEX ix_mm_lot_link_set_lot_id ON mm_lot_link USING btree (set_lot_id);
CREATE INDEX ix_mm_lot_link_company_id ON mm_lot_link (company_id);
ALTER TABLE mm_monthly_inventory ADD CONSTRAINT fk_mm_monthly_inventory_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_monthly_inventory ADD CONSTRAINT fk_mm_monthly_inventory_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_monthly_inventory ADD CONSTRAINT fk_mm_monthly_inventory_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_monthly_inventory_item_id ON mm_monthly_inventory USING btree (item_id);
CREATE INDEX ix_mm_monthly_inventory_warehouse_id ON mm_monthly_inventory USING btree (warehouse_id);
CREATE INDEX ix_mm_monthly_inventory_company_id ON mm_monthly_inventory (company_id);
ALTER TABLE mm_onhand ADD CONSTRAINT fk_mm_onhand_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_onhand ADD CONSTRAINT fk_mm_onhand_location_id FOREIGN KEY (location_id) REFERENCES bc_location(id);
ALTER TABLE mm_onhand ADD CONSTRAINT fk_mm_onhand_lot_id FOREIGN KEY (lot_id) REFERENCES mm_lot(id);
ALTER TABLE mm_onhand ADD CONSTRAINT fk_mm_onhand_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_onhand ADD CONSTRAINT fk_mm_onhand_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_onhand_location_id ON mm_onhand USING btree (location_id);
CREATE INDEX ix_mm_onhand_lot_id ON mm_onhand USING btree (lot_id);
CREATE INDEX ix_mm_onhand_warehouse_id ON mm_onhand USING btree (warehouse_id);
CREATE INDEX ix_mm_onhand_company_id ON mm_onhand (company_id);
ALTER TABLE mm_pallet ADD CONSTRAINT fk_mm_pallet_goods_receipt_line_id FOREIGN KEY (goods_receipt_line_id) REFERENCES mm_goods_receipt_line(id);
ALTER TABLE mm_pallet ADD CONSTRAINT fk_mm_pallet_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_pallet ADD CONSTRAINT fk_mm_pallet_location_id FOREIGN KEY (location_id) REFERENCES bc_location(id);
ALTER TABLE mm_pallet ADD CONSTRAINT fk_mm_pallet_lot_id FOREIGN KEY (lot_id) REFERENCES mm_lot(id);
ALTER TABLE mm_pallet ADD CONSTRAINT fk_mm_pallet_parent_pallet_id FOREIGN KEY (parent_pallet_id) REFERENCES mm_pallet(id);
ALTER TABLE mm_pallet ADD CONSTRAINT fk_mm_pallet_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_pallet ADD CONSTRAINT fk_mm_pallet_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_pallet_goods_receipt_line_id ON mm_pallet USING btree (goods_receipt_line_id);
CREATE INDEX ix_mm_pallet_item_id ON mm_pallet USING btree (item_id, warehouse_id, location_id, lot_id);
CREATE INDEX ix_mm_pallet_location_id ON mm_pallet USING btree (location_id);
CREATE INDEX ix_mm_pallet_lot_id ON mm_pallet USING btree (lot_id);
CREATE INDEX ix_mm_pallet_parent_pallet_id ON mm_pallet USING btree (parent_pallet_id);
CREATE INDEX ix_mm_pallet_warehouse_id ON mm_pallet USING btree (warehouse_id);
ALTER TABLE mm_pallet ADD CONSTRAINT uq_mm_pallet_company_id_pallet_no UNIQUE (company_id, pallet_no);
ALTER TABLE mm_pallet_event ADD CONSTRAINT fk_mm_pallet_event_pallet_id FOREIGN KEY (pallet_id) REFERENCES mm_pallet(id);
ALTER TABLE mm_pallet_event ADD CONSTRAINT fk_mm_pallet_event_related_pallet_id FOREIGN KEY (related_pallet_id) REFERENCES mm_pallet(id);
ALTER TABLE mm_pallet_event ADD CONSTRAINT fk_mm_pallet_event_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_pallet_event_pallet_id ON mm_pallet_event USING btree (pallet_id);
CREATE INDEX ix_mm_pallet_event_related_pallet_id ON mm_pallet_event USING btree (related_pallet_id);
CREATE INDEX ix_mm_pallet_event_company_id ON mm_pallet_event (company_id);
ALTER TABLE mm_purchase_order ADD CONSTRAINT fk_mm_purchase_order_business_place_id FOREIGN KEY (business_place_id) REFERENCES bc_business_place(id);
ALTER TABLE mm_purchase_order ADD CONSTRAINT fk_mm_purchase_order_vendor_id FOREIGN KEY (vendor_id) REFERENCES bc_vendor(id);
ALTER TABLE mm_purchase_order ADD CONSTRAINT fk_mm_purchase_order_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_purchase_order ADD CONSTRAINT fk_mm_purchase_order_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_purchase_order_business_place_id ON mm_purchase_order USING btree (business_place_id);
CREATE INDEX ix_mm_purchase_order_vendor_id ON mm_purchase_order USING btree (vendor_id);
CREATE INDEX ix_mm_purchase_order_warehouse_id ON mm_purchase_order USING btree (warehouse_id);
ALTER TABLE mm_purchase_order ADD CONSTRAINT uq_mm_purchase_order_company_id_po_no UNIQUE (company_id, po_no);
ALTER TABLE mm_purchase_order_line ADD CONSTRAINT fk_mm_purchase_order_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_purchase_order_line ADD CONSTRAINT fk_mm_purchase_order_line_purchase_order_id FOREIGN KEY (purchase_order_id) REFERENCES mm_purchase_order(id) ON DELETE CASCADE;
ALTER TABLE mm_purchase_order_line ADD CONSTRAINT fk_mm_purchase_order_line_tax_code_id FOREIGN KEY (tax_code_id) REFERENCES bc_tax_code(id);
ALTER TABLE mm_purchase_order_line ADD CONSTRAINT fk_mm_purchase_order_line_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_purchase_order_line ADD CONSTRAINT fk_mm_purchase_order_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_purchase_order_line_item_id ON mm_purchase_order_line USING btree (item_id);
CREATE INDEX ix_mm_purchase_order_line_tax_code_id ON mm_purchase_order_line USING btree (tax_code_id);
CREATE INDEX ix_mm_purchase_order_line_warehouse_id ON mm_purchase_order_line USING btree (warehouse_id);
CREATE INDEX ix_mm_purchase_order_line_company_id ON mm_purchase_order_line (company_id);
ALTER TABLE mm_purchase_simulation ADD CONSTRAINT fk_mm_purchase_simulation_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE mm_purchase_simulation ADD CONSTRAINT uq_mm_purchase_simulation_company_id_ps_no UNIQUE (company_id, ps_no);
ALTER TABLE mm_purchase_simulation_line ADD CONSTRAINT fk_mm_purchase_simulation_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_purchase_simulation_line ADD CONSTRAINT fk_mm_purchase_simulation_line_purchase_simulation_id FOREIGN KEY (purchase_simulation_id) REFERENCES mm_purchase_simulation(id);
ALTER TABLE mm_purchase_simulation_line ADD CONSTRAINT fk_mm_purchase_simulation_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_purchase_simulation_line_item_id ON mm_purchase_simulation_line USING btree (item_id);
CREATE INDEX ix_mm_purchase_simulation_line_company_id ON mm_purchase_simulation_line (company_id);
ALTER TABLE mm_stock_count ADD CONSTRAINT fk_mm_stock_count_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_stock_count ADD CONSTRAINT fk_mm_stock_count_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_stock_count_warehouse_id ON mm_stock_count USING btree (warehouse_id);
ALTER TABLE mm_stock_count ADD CONSTRAINT uq_mm_stock_count_company_id_ct_no UNIQUE (company_id, ct_no);
ALTER TABLE mm_stock_count_line ADD CONSTRAINT fk_mm_stock_count_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_stock_count_line ADD CONSTRAINT fk_mm_stock_count_line_location_id FOREIGN KEY (location_id) REFERENCES bc_location(id);
ALTER TABLE mm_stock_count_line ADD CONSTRAINT fk_mm_stock_count_line_lot_id FOREIGN KEY (lot_id) REFERENCES mm_lot(id);
ALTER TABLE mm_stock_count_line ADD CONSTRAINT fk_mm_stock_count_line_stock_count_id FOREIGN KEY (stock_count_id) REFERENCES mm_stock_count(id) ON DELETE CASCADE;
ALTER TABLE mm_stock_count_line ADD CONSTRAINT fk_mm_stock_count_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_stock_count_line_item_id ON mm_stock_count_line USING btree (item_id);
CREATE INDEX ix_mm_stock_count_line_location_id ON mm_stock_count_line USING btree (location_id);
CREATE INDEX ix_mm_stock_count_line_lot_id ON mm_stock_count_line USING btree (lot_id);
CREATE INDEX ix_mm_stock_count_line_company_id ON mm_stock_count_line (company_id);
ALTER TABLE mm_stock_transfer ADD CONSTRAINT fk_mm_stock_transfer_from_warehouse_id FOREIGN KEY (from_warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_stock_transfer ADD CONSTRAINT fk_mm_stock_transfer_to_warehouse_id FOREIGN KEY (to_warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_stock_transfer ADD CONSTRAINT fk_mm_stock_transfer_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_stock_transfer_from_warehouse_id ON mm_stock_transfer USING btree (from_warehouse_id);
CREATE INDEX ix_mm_stock_transfer_to_warehouse_id ON mm_stock_transfer USING btree (to_warehouse_id);
ALTER TABLE mm_stock_transfer ADD CONSTRAINT uq_mm_stock_transfer_company_id_transfer_no UNIQUE (company_id, transfer_no);
ALTER TABLE mm_stock_transfer_line ADD CONSTRAINT fk_mm_stock_transfer_line_from_location_id FOREIGN KEY (from_location_id) REFERENCES bc_location(id);
ALTER TABLE mm_stock_transfer_line ADD CONSTRAINT fk_mm_stock_transfer_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_stock_transfer_line ADD CONSTRAINT fk_mm_stock_transfer_line_lot_id FOREIGN KEY (lot_id) REFERENCES mm_lot(id);
ALTER TABLE mm_stock_transfer_line ADD CONSTRAINT fk_mm_stock_transfer_line_pallet_id FOREIGN KEY (pallet_id) REFERENCES mm_pallet(id);
ALTER TABLE mm_stock_transfer_line ADD CONSTRAINT fk_mm_stock_transfer_line_stock_transfer_id FOREIGN KEY (stock_transfer_id) REFERENCES mm_stock_transfer(id) ON DELETE CASCADE;
ALTER TABLE mm_stock_transfer_line ADD CONSTRAINT fk_mm_stock_transfer_line_to_location_id FOREIGN KEY (to_location_id) REFERENCES bc_location(id);
ALTER TABLE mm_stock_transfer_line ADD CONSTRAINT fk_mm_stock_transfer_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_stock_transfer_line_from_location_id ON mm_stock_transfer_line USING btree (from_location_id);
CREATE INDEX ix_mm_stock_transfer_line_item_id ON mm_stock_transfer_line USING btree (item_id);
CREATE INDEX ix_mm_stock_transfer_line_lot_id ON mm_stock_transfer_line USING btree (lot_id);
CREATE INDEX ix_mm_stock_transfer_line_pallet_id ON mm_stock_transfer_line USING btree (pallet_id);
CREATE INDEX ix_mm_stock_transfer_line_to_location_id ON mm_stock_transfer_line USING btree (to_location_id);
CREATE INDEX ix_mm_stock_transfer_line_company_id ON mm_stock_transfer_line (company_id);
ALTER TABLE mm_supplier_invoice ADD CONSTRAINT fk_mm_supplier_invoice_business_place_id FOREIGN KEY (business_place_id) REFERENCES bc_business_place(id);
ALTER TABLE mm_supplier_invoice ADD CONSTRAINT fk_mm_supplier_invoice_vendor_id FOREIGN KEY (vendor_id) REFERENCES bc_vendor(id);
ALTER TABLE mm_supplier_invoice ADD CONSTRAINT fk_mm_supplier_invoice_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_supplier_invoice_business_place_id ON mm_supplier_invoice USING btree (business_place_id);
CREATE INDEX ix_mm_supplier_invoice_invoice_dt ON mm_supplier_invoice USING btree (invoice_dt);
CREATE INDEX ix_mm_supplier_invoice_vendor_id ON mm_supplier_invoice USING btree (vendor_id);
CREATE UNIQUE INDEX uq_mm_supplier_invoice_vendor_id_ref_no ON mm_supplier_invoice USING btree (vendor_id, ref_no) WHERE ((status)::text <> 'VO'::text);
ALTER TABLE mm_supplier_invoice ADD CONSTRAINT uq_mm_supplier_invoice_company_id_invoice_no UNIQUE (company_id, invoice_no);
ALTER TABLE mm_supplier_invoice_line ADD CONSTRAINT fk_mm_supplier_invoice_line_goods_receipt_line_id FOREIGN KEY (goods_receipt_line_id) REFERENCES mm_goods_receipt_line(id);
ALTER TABLE mm_supplier_invoice_line ADD CONSTRAINT fk_mm_supplier_invoice_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_supplier_invoice_line ADD CONSTRAINT fk_mm_supplier_invoice_line_supplier_invoice_id FOREIGN KEY (supplier_invoice_id) REFERENCES mm_supplier_invoice(id) ON DELETE CASCADE;
ALTER TABLE mm_supplier_invoice_line ADD CONSTRAINT fk_mm_supplier_invoice_line_tax_code_id FOREIGN KEY (tax_code_id) REFERENCES bc_tax_code(id);
ALTER TABLE mm_supplier_invoice_line ADD CONSTRAINT fk_mm_supplier_invoice_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_supplier_invoice_line_goods_receipt_line_id ON mm_supplier_invoice_line USING btree (goods_receipt_line_id);
CREATE INDEX ix_mm_supplier_invoice_line_item_id ON mm_supplier_invoice_line USING btree (item_id);
CREATE INDEX ix_mm_supplier_invoice_line_tax_code_id ON mm_supplier_invoice_line USING btree (tax_code_id);
CREATE INDEX ix_mm_supplier_invoice_line_company_id ON mm_supplier_invoice_line (company_id);
ALTER TABLE mm_unplanned_receipt ADD CONSTRAINT fk_mm_unplanned_receipt_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_unplanned_receipt ADD CONSTRAINT fk_mm_unplanned_receipt_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_unplanned_receipt_warehouse_id ON mm_unplanned_receipt USING btree (warehouse_id);
ALTER TABLE mm_unplanned_receipt ADD CONSTRAINT uq_mm_unplanned_receipt_company_id_ur_no UNIQUE (company_id, ur_no);
ALTER TABLE mm_unplanned_receipt_line ADD CONSTRAINT fk_mm_unplanned_receipt_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE mm_unplanned_receipt_line ADD CONSTRAINT fk_mm_unplanned_receipt_line_location_id FOREIGN KEY (location_id) REFERENCES bc_location(id);
ALTER TABLE mm_unplanned_receipt_line ADD CONSTRAINT fk_mm_unplanned_receipt_line_lot_id FOREIGN KEY (lot_id) REFERENCES mm_lot(id);
ALTER TABLE mm_unplanned_receipt_line ADD CONSTRAINT fk_mm_unplanned_receipt_line_unplanned_receipt_id FOREIGN KEY (unplanned_receipt_id) REFERENCES mm_unplanned_receipt(id) ON DELETE CASCADE;
ALTER TABLE mm_unplanned_receipt_line ADD CONSTRAINT fk_mm_unplanned_receipt_line_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE mm_unplanned_receipt_line ADD CONSTRAINT fk_mm_unplanned_receipt_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_mm_unplanned_receipt_line_item_id ON mm_unplanned_receipt_line USING btree (item_id);
CREATE INDEX ix_mm_unplanned_receipt_line_location_id ON mm_unplanned_receipt_line USING btree (location_id);
CREATE INDEX ix_mm_unplanned_receipt_line_lot_id ON mm_unplanned_receipt_line USING btree (lot_id);
CREATE INDEX ix_mm_unplanned_receipt_line_warehouse_id ON mm_unplanned_receipt_line USING btree (warehouse_id);
CREATE INDEX ix_mm_unplanned_receipt_line_company_id ON mm_unplanned_receipt_line (company_id);
ALTER TABLE sd_ar_clear ADD CONSTRAINT fk_sd_ar_clear_ar_receipt_id FOREIGN KEY (ar_receipt_id) REFERENCES sd_ar_receipt(id);
ALTER TABLE sd_ar_clear ADD CONSTRAINT fk_sd_ar_clear_sales_invoice_id FOREIGN KEY (sales_invoice_id) REFERENCES sd_sales_invoice(id);
ALTER TABLE sd_ar_clear ADD CONSTRAINT fk_sd_ar_clear_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_ar_clear_sales_invoice_id ON sd_ar_clear USING btree (sales_invoice_id);
CREATE INDEX ix_sd_ar_clear_company_id ON sd_ar_clear (company_id);
ALTER TABLE sd_ar_receipt ADD CONSTRAINT fk_sd_ar_receipt_business_place_id FOREIGN KEY (business_place_id) REFERENCES bc_business_place(id);
ALTER TABLE sd_ar_receipt ADD CONSTRAINT fk_sd_ar_receipt_customer_id FOREIGN KEY (customer_id) REFERENCES bc_customer(id);
ALTER TABLE sd_ar_receipt ADD CONSTRAINT fk_sd_ar_receipt_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_ar_receipt_business_place_id ON sd_ar_receipt USING btree (business_place_id);
CREATE INDEX ix_sd_ar_receipt_customer_id_cls_dt ON sd_ar_receipt USING btree (customer_id, cls_dt);
ALTER TABLE sd_ar_receipt ADD CONSTRAINT uq_sd_ar_receipt_company_id_cls_ar_no UNIQUE (company_id, cls_ar_no);
ALTER TABLE sd_bom ADD CONSTRAINT fk_sd_bom_child_item_id FOREIGN KEY (child_item_id) REFERENCES bc_item(id);
ALTER TABLE sd_bom ADD CONSTRAINT fk_sd_bom_parent_item_id FOREIGN KEY (parent_item_id) REFERENCES bc_item(id);
ALTER TABLE sd_bom ADD CONSTRAINT fk_sd_bom_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_bom_child_item_id ON sd_bom USING btree (child_item_id);
CREATE INDEX ix_sd_bom_company_id ON sd_bom (company_id);
ALTER TABLE sd_cm_apply ADD CONSTRAINT fk_sd_cm_apply_sales_invoice_id FOREIGN KEY (sales_invoice_id) REFERENCES sd_sales_invoice(id);
ALTER TABLE sd_cm_apply ADD CONSTRAINT fk_sd_cm_apply_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_cm_apply_company_id ON sd_cm_apply (company_id);
ALTER TABLE sd_cm_clear ADD CONSTRAINT fk_sd_cm_clear_cm_apply_id FOREIGN KEY (cm_apply_id) REFERENCES sd_cm_apply(id);
ALTER TABLE sd_cm_clear ADD CONSTRAINT fk_sd_cm_clear_credit_memo_id FOREIGN KEY (credit_memo_id) REFERENCES sd_sales_invoice(id);
ALTER TABLE sd_cm_clear ADD CONSTRAINT fk_sd_cm_clear_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_cm_clear_credit_memo_id ON sd_cm_clear USING btree (credit_memo_id);
CREATE INDEX ix_sd_cm_clear_company_id ON sd_cm_clear (company_id);
ALTER TABLE sd_customer_opening_balance ADD CONSTRAINT fk_sd_customer_opening_balance_customer_id FOREIGN KEY (customer_id) REFERENCES bc_customer(id);
ALTER TABLE sd_customer_opening_balance ADD CONSTRAINT fk_sd_customer_opening_balance_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_customer_opening_balance_customer_id ON sd_customer_opening_balance USING btree (customer_id);
ALTER TABLE sd_customer_opening_balance ADD CONSTRAINT uq_sd_customer_opening_balance_company_id_no UNIQUE (company_id, no);
ALTER TABLE sd_customer_tax_exemption ADD CONSTRAINT fk_sd_customer_tax_exemption_customer_id FOREIGN KEY (customer_id) REFERENCES bc_customer(id);
ALTER TABLE sd_customer_tax_exemption ADD CONSTRAINT fk_sd_customer_tax_exemption_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_customer_tax_exemption_customer_id_state_code ON sd_customer_tax_exemption USING btree (customer_id, state_code);
CREATE INDEX ix_sd_customer_tax_exemption_company_id ON sd_customer_tax_exemption (company_id);
ALTER TABLE sd_discount_rate ADD CONSTRAINT fk_sd_discount_rate_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE sd_discount_rate ADD CONSTRAINT uq_sd_discount_rate_company_id_discount_code UNIQUE (company_id, discount_code);
ALTER TABLE sd_mrp_part ADD CONSTRAINT fk_sd_mrp_part_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE sd_mrp_part ADD CONSTRAINT fk_sd_mrp_part_mrp_run_id FOREIGN KEY (mrp_run_id) REFERENCES sd_mrp_run(id);
ALTER TABLE sd_mrp_part ADD CONSTRAINT fk_sd_mrp_part_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_mrp_part_item_id ON sd_mrp_part USING btree (item_id);
CREATE INDEX ix_sd_mrp_part_company_id ON sd_mrp_part (company_id);
ALTER TABLE sd_mrp_product ADD CONSTRAINT fk_sd_mrp_product_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE sd_mrp_product ADD CONSTRAINT fk_sd_mrp_product_mrp_run_id FOREIGN KEY (mrp_run_id) REFERENCES sd_mrp_run(id);
ALTER TABLE sd_mrp_product ADD CONSTRAINT fk_sd_mrp_product_sales_order_line_id FOREIGN KEY (sales_order_line_id) REFERENCES sd_sales_order_line(id);
ALTER TABLE sd_mrp_product ADD CONSTRAINT fk_sd_mrp_product_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_mrp_product_item_id ON sd_mrp_product USING btree (item_id);
CREATE INDEX ix_sd_mrp_product_sales_order_line_id ON sd_mrp_product USING btree (sales_order_line_id);
CREATE INDEX ix_sd_mrp_product_company_id ON sd_mrp_product (company_id);
ALTER TABLE sd_mrp_run ADD CONSTRAINT fk_sd_mrp_run_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE sd_mrp_run ADD CONSTRAINT uq_sd_mrp_run_company_id_mrp_no UNIQUE (company_id, mrp_no);
ALTER TABLE sd_production_result ADD CONSTRAINT fk_sd_production_result_sales_order_id FOREIGN KEY (sales_order_id) REFERENCES sd_sales_order(id);
ALTER TABLE sd_production_result ADD CONSTRAINT fk_sd_production_result_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_production_result_sales_order_id ON sd_production_result USING btree (sales_order_id);
ALTER TABLE sd_production_result ADD CONSTRAINT uq_sd_production_result_company_id_prod_no UNIQUE (company_id, prod_no);
ALTER TABLE sd_production_result_line ADD CONSTRAINT fk_sd_production_result_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE sd_production_result_line ADD CONSTRAINT fk_sd_production_result_line_production_result_id FOREIGN KEY (production_result_id) REFERENCES sd_production_result(id);
ALTER TABLE sd_production_result_line ADD CONSTRAINT fk_sd_production_result_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_production_result_line_item_id ON sd_production_result_line USING btree (item_id);
CREATE INDEX ix_sd_production_result_line_company_id ON sd_production_result_line (company_id);
ALTER TABLE sd_sales_invoice ADD CONSTRAINT fk_sd_sales_invoice_business_place_id FOREIGN KEY (business_place_id) REFERENCES bc_business_place(id);
ALTER TABLE sd_sales_invoice ADD CONSTRAINT fk_sd_sales_invoice_customer_id FOREIGN KEY (customer_id) REFERENCES bc_customer(id);
ALTER TABLE sd_sales_invoice ADD CONSTRAINT fk_sd_sales_invoice_sales_order_id FOREIGN KEY (sales_order_id) REFERENCES sd_sales_order(id);
ALTER TABLE sd_sales_invoice ADD CONSTRAINT fk_sd_sales_invoice_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE sd_sales_invoice ADD CONSTRAINT fk_sd_sales_invoice_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_sales_invoice_business_place_id ON sd_sales_invoice USING btree (business_place_id);
CREATE INDEX ix_sd_sales_invoice_customer_id ON sd_sales_invoice USING btree (customer_id);
CREATE INDEX ix_sd_sales_invoice_sales_order_id ON sd_sales_invoice USING btree (sales_order_id);
CREATE INDEX ix_sd_sales_invoice_type_dn_dt ON sd_sales_invoice USING btree (type, dn_dt);
CREATE INDEX ix_sd_sales_invoice_warehouse_id ON sd_sales_invoice USING btree (warehouse_id);
ALTER TABLE sd_sales_invoice ADD CONSTRAINT uq_sd_sales_invoice_company_id_dn_no UNIQUE (company_id, dn_no);
ALTER TABLE sd_sales_invoice_line ADD CONSTRAINT fk_sd_sales_invoice_line_cancelled_invoice_line_id FOREIGN KEY (cancelled_invoice_line_id) REFERENCES sd_sales_invoice_line(id);
ALTER TABLE sd_sales_invoice_line ADD CONSTRAINT fk_sd_sales_invoice_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE sd_sales_invoice_line ADD CONSTRAINT fk_sd_sales_invoice_line_location_id FOREIGN KEY (location_id) REFERENCES bc_location(id);
ALTER TABLE sd_sales_invoice_line ADD CONSTRAINT fk_sd_sales_invoice_line_lot_id FOREIGN KEY (lot_id) REFERENCES mm_lot(id);
ALTER TABLE sd_sales_invoice_line ADD CONSTRAINT fk_sd_sales_invoice_line_sales_invoice_id FOREIGN KEY (sales_invoice_id) REFERENCES sd_sales_invoice(id) ON DELETE CASCADE;
ALTER TABLE sd_sales_invoice_line ADD CONSTRAINT fk_sd_sales_invoice_line_sales_order_line_id FOREIGN KEY (sales_order_line_id) REFERENCES sd_sales_order_line(id);
ALTER TABLE sd_sales_invoice_line ADD CONSTRAINT fk_sd_sales_invoice_line_shipment_line_id FOREIGN KEY (shipment_line_id) REFERENCES sd_shipment_line(id);
ALTER TABLE sd_sales_invoice_line ADD CONSTRAINT fk_sd_sales_invoice_line_tax_code_id FOREIGN KEY (tax_code_id) REFERENCES bc_tax_code(id);
ALTER TABLE sd_sales_invoice_line ADD CONSTRAINT fk_sd_sales_invoice_line_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE sd_sales_invoice_line ADD CONSTRAINT fk_sd_sales_invoice_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_sales_invoice_line_cancelled_invoice_line_id ON sd_sales_invoice_line USING btree (cancelled_invoice_line_id);
CREATE INDEX ix_sd_sales_invoice_line_item_id ON sd_sales_invoice_line USING btree (item_id);
CREATE INDEX ix_sd_sales_invoice_line_location_id ON sd_sales_invoice_line USING btree (location_id);
CREATE INDEX ix_sd_sales_invoice_line_lot_id ON sd_sales_invoice_line USING btree (lot_id);
CREATE INDEX ix_sd_sales_invoice_line_sales_order_line_id ON sd_sales_invoice_line USING btree (sales_order_line_id);
CREATE INDEX ix_sd_sales_invoice_line_shipment_line_id ON sd_sales_invoice_line USING btree (shipment_line_id);
CREATE INDEX ix_sd_sales_invoice_line_tax_code_id ON sd_sales_invoice_line USING btree (tax_code_id);
CREATE INDEX ix_sd_sales_invoice_line_warehouse_id ON sd_sales_invoice_line USING btree (warehouse_id);
CREATE INDEX ix_sd_sales_invoice_line_company_id ON sd_sales_invoice_line (company_id);
ALTER TABLE sd_sales_order ADD CONSTRAINT fk_sd_sales_order_business_place_id FOREIGN KEY (business_place_id) REFERENCES bc_business_place(id);
ALTER TABLE sd_sales_order ADD CONSTRAINT fk_sd_sales_order_customer_id FOREIGN KEY (customer_id) REFERENCES bc_customer(id);
ALTER TABLE sd_sales_order ADD CONSTRAINT fk_sd_sales_order_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_sales_order_business_place_id ON sd_sales_order USING btree (business_place_id);
CREATE INDEX ix_sd_sales_order_customer_id ON sd_sales_order USING btree (customer_id);
ALTER TABLE sd_sales_order ADD CONSTRAINT uq_sd_sales_order_company_id_so_no UNIQUE (company_id, so_no);
ALTER TABLE sd_sales_order_line ADD CONSTRAINT fk_sd_sales_order_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE sd_sales_order_line ADD CONSTRAINT fk_sd_sales_order_line_sales_order_id FOREIGN KEY (sales_order_id) REFERENCES sd_sales_order(id) ON DELETE CASCADE;
ALTER TABLE sd_sales_order_line ADD CONSTRAINT fk_sd_sales_order_line_tax_code_id FOREIGN KEY (tax_code_id) REFERENCES bc_tax_code(id);
ALTER TABLE sd_sales_order_line ADD CONSTRAINT fk_sd_sales_order_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_sales_order_line_item_id ON sd_sales_order_line USING btree (item_id);
CREATE INDEX ix_sd_sales_order_line_tax_code_id ON sd_sales_order_line USING btree (tax_code_id);
CREATE INDEX ix_sd_sales_order_line_company_id ON sd_sales_order_line (company_id);
ALTER TABLE sd_shipment ADD CONSTRAINT fk_sd_shipment_business_place_id FOREIGN KEY (business_place_id) REFERENCES bc_business_place(id);
ALTER TABLE sd_shipment ADD CONSTRAINT fk_sd_shipment_customer_id FOREIGN KEY (customer_id) REFERENCES bc_customer(id);
ALTER TABLE sd_shipment ADD CONSTRAINT fk_sd_shipment_sales_invoice_id FOREIGN KEY (sales_invoice_id) REFERENCES sd_sales_invoice(id);
ALTER TABLE sd_shipment ADD CONSTRAINT fk_sd_shipment_sales_order_id FOREIGN KEY (sales_order_id) REFERENCES sd_sales_order(id);
ALTER TABLE sd_shipment ADD CONSTRAINT fk_sd_shipment_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE sd_shipment ADD CONSTRAINT fk_sd_shipment_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_shipment_business_place_id ON sd_shipment USING btree (business_place_id);
CREATE INDEX ix_sd_shipment_customer_id ON sd_shipment USING btree (customer_id);
CREATE INDEX ix_sd_shipment_sales_invoice_id ON sd_shipment USING btree (sales_invoice_id);
CREATE INDEX ix_sd_shipment_sales_order_id ON sd_shipment USING btree (sales_order_id);
CREATE INDEX ix_sd_shipment_warehouse_id ON sd_shipment USING btree (warehouse_id);
ALTER TABLE sd_shipment ADD CONSTRAINT uq_sd_shipment_company_id_ship_no UNIQUE (company_id, ship_no);
ALTER TABLE sd_shipment_line ADD CONSTRAINT fk_sd_shipment_line_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id);
ALTER TABLE sd_shipment_line ADD CONSTRAINT fk_sd_shipment_line_location_id FOREIGN KEY (location_id) REFERENCES bc_location(id);
ALTER TABLE sd_shipment_line ADD CONSTRAINT fk_sd_shipment_line_lot_id FOREIGN KEY (lot_id) REFERENCES mm_lot(id);
ALTER TABLE sd_shipment_line ADD CONSTRAINT fk_sd_shipment_line_pallet_id FOREIGN KEY (pallet_id) REFERENCES mm_pallet(id);
ALTER TABLE sd_shipment_line ADD CONSTRAINT fk_sd_shipment_line_sales_invoice_line_id FOREIGN KEY (sales_invoice_line_id) REFERENCES sd_sales_invoice_line(id);
ALTER TABLE sd_shipment_line ADD CONSTRAINT fk_sd_shipment_line_sales_order_line_id FOREIGN KEY (sales_order_line_id) REFERENCES sd_sales_order_line(id);
ALTER TABLE sd_shipment_line ADD CONSTRAINT fk_sd_shipment_line_shipment_id FOREIGN KEY (shipment_id) REFERENCES sd_shipment(id) ON DELETE CASCADE;
ALTER TABLE sd_shipment_line ADD CONSTRAINT fk_sd_shipment_line_tax_code_id FOREIGN KEY (tax_code_id) REFERENCES bc_tax_code(id);
ALTER TABLE sd_shipment_line ADD CONSTRAINT fk_sd_shipment_line_warehouse_id FOREIGN KEY (warehouse_id) REFERENCES bc_warehouse(id);
ALTER TABLE sd_shipment_line ADD CONSTRAINT fk_sd_shipment_line_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
CREATE INDEX ix_sd_shipment_line_item_id ON sd_shipment_line USING btree (item_id);
CREATE INDEX ix_sd_shipment_line_location_id ON sd_shipment_line USING btree (location_id);
CREATE INDEX ix_sd_shipment_line_lot_id ON sd_shipment_line USING btree (lot_id);
CREATE INDEX ix_sd_shipment_line_pallet_id ON sd_shipment_line USING btree (pallet_id);
CREATE INDEX ix_sd_shipment_line_sales_invoice_line_id ON sd_shipment_line USING btree (sales_invoice_line_id);
CREATE INDEX ix_sd_shipment_line_sales_order_line_id ON sd_shipment_line USING btree (sales_order_line_id);
CREATE INDEX ix_sd_shipment_line_tax_code_id ON sd_shipment_line USING btree (tax_code_id);
CREATE INDEX ix_sd_shipment_line_warehouse_id ON sd_shipment_line USING btree (warehouse_id);
CREATE INDEX ix_sd_shipment_line_company_id ON sd_shipment_line (company_id);
ALTER TABLE sys_decimal_setting ADD CONSTRAINT fk_sys_decimal_setting_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE sys_decimal_setting ADD CONSTRAINT uq_sys_decimal_setting_company_id_module UNIQUE (company_id, module);
ALTER TABLE sys_document_number ADD CONSTRAINT fk_sys_document_number_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE sys_document_number ADD CONSTRAINT uq_sys_document_number_company_id_trans_type_period UNIQUE (company_id, trans_type, period);
ALTER TABLE sys_ui_setting ADD CONSTRAINT fk_sys_ui_setting_company_id FOREIGN KEY (company_id) REFERENCES bc_company (id);
ALTER TABLE sys_ui_setting ADD CONSTRAINT uq_sys_ui_setting_company_id_screen_code UNIQUE (company_id, screen_code);

-- 2d'. A new database still has sys_decimal_setting.unit_price_decimals here: Seed 0504 writes it and Seed 0600 drops it,
--      and every Schema script runs before Seed. Put the column back only where it was before this script.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = 'pg_temp.keep_sys_decimal_setting'::regclass
               AND attname = 'unit_price_decimals' AND NOT attisdropped) THEN
        ALTER TABLE sys_decimal_setting ADD COLUMN unit_price_decimals integer NOT NULL
            CONSTRAINT ck_sys_decimal_setting_unit_price_decimals CHECK (unit_price_decimals BETWEEN 0 AND 6);
    END IF;
END
$$;

-- 2e. Foreign keys into the recreated tables from tables that stayed
ALTER TABLE bc_item_translation ADD CONSTRAINT fk_bc_item_translation_item_id FOREIGN KEY (item_id) REFERENCES bc_item(id) ON DELETE CASCADE;
ALTER TABLE bc_tax_code_translation ADD CONSTRAINT fk_bc_tax_code_translation_tax_code_id FOREIGN KEY (tax_code_id) REFERENCES bc_tax_code(id) ON DELETE CASCADE;
ALTER TABLE sys_app_user ADD CONSTRAINT fk_sys_app_user_default_warehouse_id FOREIGN KEY (default_warehouse_id) REFERENCES bc_warehouse(id);
