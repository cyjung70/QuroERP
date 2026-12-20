-- Draft and confirmed documents (TASK-CORE-112, document-state.md 1, BC-BR-601). Sales orders, shipments, goods receipts and
-- supplier invoices get a confirm status apart from their progress status:
--   confirm_status: Major CONFIRM_STATUS, DR draft or CF confirmed. A draft comes from the create API with draft: true (AI or an
--                   interface) and moves no stock, balance or posting event; a screen save is confirmed at once.
--   confirmed_at, confirmed_by: the last confirmation; empty for a draft.
-- Every row already there and every screen save is CF, so the default fills the existing rows.
-- The index serves the drafts waiting count and the review lists of one company.
-- An applied script is not changed. Later changes go into a new script.

ALTER TABLE sd_sales_order ADD COLUMN IF NOT EXISTS confirm_status varchar NOT NULL DEFAULT 'CF';
ALTER TABLE sd_sales_order ADD COLUMN IF NOT EXISTS confirmed_at timestamptz NULL;
ALTER TABLE sd_sales_order ADD COLUMN IF NOT EXISTS confirmed_by varchar NULL;
ALTER TABLE sd_sales_order ADD CONSTRAINT ck_sd_sales_order_confirm_status CHECK (confirm_status IN ('DR', 'CF'));
CREATE INDEX IF NOT EXISTS ix_sd_sales_order_company_id_confirm_status ON sd_sales_order (company_id, confirm_status);

ALTER TABLE sd_shipment ADD COLUMN IF NOT EXISTS confirm_status varchar NOT NULL DEFAULT 'CF';
ALTER TABLE sd_shipment ADD COLUMN IF NOT EXISTS confirmed_at timestamptz NULL;
ALTER TABLE sd_shipment ADD COLUMN IF NOT EXISTS confirmed_by varchar NULL;
ALTER TABLE sd_shipment ADD CONSTRAINT ck_sd_shipment_confirm_status CHECK (confirm_status IN ('DR', 'CF'));
CREATE INDEX IF NOT EXISTS ix_sd_shipment_company_id_confirm_status ON sd_shipment (company_id, confirm_status);

ALTER TABLE mm_goods_receipt ADD COLUMN IF NOT EXISTS confirm_status varchar NOT NULL DEFAULT 'CF';
ALTER TABLE mm_goods_receipt ADD COLUMN IF NOT EXISTS confirmed_at timestamptz NULL;
ALTER TABLE mm_goods_receipt ADD COLUMN IF NOT EXISTS confirmed_by varchar NULL;
ALTER TABLE mm_goods_receipt ADD CONSTRAINT ck_mm_goods_receipt_confirm_status CHECK (confirm_status IN ('DR', 'CF'));
CREATE INDEX IF NOT EXISTS ix_mm_goods_receipt_company_id_confirm_status ON mm_goods_receipt (company_id, confirm_status);

ALTER TABLE mm_supplier_invoice ADD COLUMN IF NOT EXISTS confirm_status varchar NOT NULL DEFAULT 'CF';
ALTER TABLE mm_supplier_invoice ADD COLUMN IF NOT EXISTS confirmed_at timestamptz NULL;
ALTER TABLE mm_supplier_invoice ADD COLUMN IF NOT EXISTS confirmed_by varchar NULL;
ALTER TABLE mm_supplier_invoice ADD CONSTRAINT ck_mm_supplier_invoice_confirm_status CHECK (confirm_status IN ('DR', 'CF'));
CREATE INDEX IF NOT EXISTS ix_mm_supplier_invoice_company_id_confirm_status ON mm_supplier_invoice (company_id, confirm_status);
