-- Home summary (app-shell.md 7.1, 7.2): GET /api/home/summary counts the company's documents by status on every request and
-- answers within 500ms. Each count reads one company's rows of one status through these indexes instead of the whole table.
CREATE INDEX IF NOT EXISTS ix_sd_sales_order_company_id_so_dt ON sd_sales_order (company_id, so_dt);
CREATE INDEX IF NOT EXISTS ix_sd_sales_order_company_id_status ON sd_sales_order (company_id, status);
CREATE INDEX IF NOT EXISTS ix_mm_purchase_order_company_id_status ON mm_purchase_order (company_id, status);
CREATE INDEX IF NOT EXISTS ix_mm_supplier_invoice_company_id_status ON mm_supplier_invoice (company_id, status);
CREATE INDEX IF NOT EXISTS ix_mm_goods_receipt_company_id ON mm_goods_receipt (company_id);
CREATE INDEX IF NOT EXISTS ix_sd_shipment_company_id_status ON sd_shipment (company_id, status);
CREATE INDEX IF NOT EXISTS ix_sd_sales_invoice_company_id_type_status ON sd_sales_invoice (company_id, type, status);
CREATE INDEX IF NOT EXISTS ix_mm_onhand_company_id_item_id_warehouse_id ON mm_onhand (company_id, item_id, warehouse_id);
