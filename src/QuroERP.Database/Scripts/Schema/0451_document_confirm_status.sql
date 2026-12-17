-- Draft and confirmed documents (TASK-CORE-112, document-state.md 1, BC-BR-601). The sales order, shipment, goods receipt and
-- supplier invoice headers get the confirm status (Major CONFIRM_STATUS: DR draft, CF confirmed) apart from their progress status,
-- and when and by whom they were last confirmed. Existing rows are confirmed (CF) through the default. The index serves the
-- confirm waiting count and the review lists.
-- Running it again changes nothing. An applied script is not changed. Later changes go into a new script.

ALTER TABLE sd_sales_order ADD COLUMN IF NOT EXISTS confirm_status varchar NOT NULL DEFAULT 'CF';
ALTER TABLE sd_sales_order ADD COLUMN IF NOT EXISTS confirmed_at timestamptz;
ALTER TABLE sd_sales_order ADD COLUMN IF NOT EXISTS confirmed_by varchar;
ALTER TABLE sd_sales_order DROP CONSTRAINT IF EXISTS ck_sd_sales_order_confirm_status;
ALTER TABLE sd_sales_order ADD CONSTRAINT ck_sd_sales_order_confirm_status CHECK (confirm_status IN ('DR', 'CF'));
CREATE INDEX IF NOT EXISTS ix_sd_sales_order_company_id_confirm_status ON sd_sales_order (company_id, confirm_status);

ALTER TABLE sd_shipment ADD COLUMN IF NOT EXISTS confirm_status varchar NOT NULL DEFAULT 'CF';
ALTER TABLE sd_shipment ADD COLUMN IF NOT EXISTS confirmed_at timestamptz;
ALTER TABLE sd_shipment ADD COLUMN IF NOT EXISTS confirmed_by varchar;
ALTER TABLE sd_shipment DROP CONSTRAINT IF EXISTS ck_sd_shipment_confirm_status;
ALTER TABLE sd_shipment ADD CONSTRAINT ck_sd_shipment_confirm_status CHECK (confirm_status IN ('DR', 'CF'));
CREATE INDEX IF NOT EXISTS ix_sd_shipment_company_id_confirm_status ON sd_shipment (company_id, confirm_status);

ALTER TABLE mm_goods_receipt ADD COLUMN IF NOT EXISTS confirm_status varchar NOT NULL DEFAULT 'CF';
ALTER TABLE mm_goods_receipt ADD COLUMN IF NOT EXISTS confirmed_at timestamptz;
ALTER TABLE mm_goods_receipt ADD COLUMN IF NOT EXISTS confirmed_by varchar;
ALTER TABLE mm_goods_receipt DROP CONSTRAINT IF EXISTS ck_mm_goods_receipt_confirm_status;
ALTER TABLE mm_goods_receipt ADD CONSTRAINT ck_mm_goods_receipt_confirm_status CHECK (confirm_status IN ('DR', 'CF'));
CREATE INDEX IF NOT EXISTS ix_mm_goods_receipt_company_id_confirm_status ON mm_goods_receipt (company_id, confirm_status);

ALTER TABLE mm_supplier_invoice ADD COLUMN IF NOT EXISTS confirm_status varchar NOT NULL DEFAULT 'CF';
ALTER TABLE mm_supplier_invoice ADD COLUMN IF NOT EXISTS confirmed_at timestamptz;
ALTER TABLE mm_supplier_invoice ADD COLUMN IF NOT EXISTS confirmed_by varchar;
ALTER TABLE mm_supplier_invoice DROP CONSTRAINT IF EXISTS ck_mm_supplier_invoice_confirm_status;
ALTER TABLE mm_supplier_invoice ADD CONSTRAINT ck_mm_supplier_invoice_confirm_status CHECK (confirm_status IN ('DR', 'CF'));
CREATE INDEX IF NOT EXISTS ix_mm_supplier_invoice_company_id_confirm_status ON mm_supplier_invoice (company_id, confirm_status);
