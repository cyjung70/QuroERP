-- VAT included or excluded moves from the tax code to the document header (TASK-CORE-079, BC-BR-504, BC-BR-549, BC-BR-550,
-- BC-BR-555). Documents get tax_included (false = VAT excluded); customers and vendors get a default that may be empty (then the
-- company default applies). Documents whose lines use a price-included tax code become tax_included before the tax code flag
-- is dropped, so their amounts stay the same.

-- Document headers: sales order, sales invoice and Credit Memo, purchase order, goods receipt, supplier invoice and Debit Memo.
-- Quotations have no table yet; the quotation task adds the column with the same rule.
ALTER TABLE sd_sales_order ADD COLUMN IF NOT EXISTS tax_included boolean NOT NULL DEFAULT false;
ALTER TABLE sd_sales_invoice ADD COLUMN IF NOT EXISTS tax_included boolean NOT NULL DEFAULT false;
ALTER TABLE mm_purchase_order ADD COLUMN IF NOT EXISTS tax_included boolean NOT NULL DEFAULT false;
ALTER TABLE mm_goods_receipt ADD COLUMN IF NOT EXISTS tax_included boolean NOT NULL DEFAULT false;
ALTER TABLE mm_supplier_invoice ADD COLUMN IF NOT EXISTS tax_included boolean NOT NULL DEFAULT false;

-- Partner defaults (NULL = use the company default)
ALTER TABLE bc_customer ADD COLUMN IF NOT EXISTS tax_included boolean;
ALTER TABLE bc_vendor ADD COLUMN IF NOT EXISTS tax_included boolean;

-- Company default, set on the localization setting screen (BC-BR-550). KR only; US stays false.
ALTER TABLE bc_company ADD COLUMN IF NOT EXISTS tax_included_default boolean NOT NULL DEFAULT false;

-- A document that used a price-included tax code keeps its meaning as a VAT-included document (BC-BR-504)
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'bc_tax_code' AND column_name = 'price_included') THEN
        UPDATE sd_sales_order h SET tax_included = true
        WHERE EXISTS (SELECT 1 FROM sd_sales_order_line l JOIN bc_tax_code t ON t.id = l.tax_code_id
                      WHERE l.sales_order_id = h.id AND t.price_included);
        UPDATE sd_sales_invoice h SET tax_included = true
        WHERE EXISTS (SELECT 1 FROM sd_sales_invoice_line l JOIN bc_tax_code t ON t.id = l.tax_code_id
                      WHERE l.sales_invoice_id = h.id AND t.price_included);
        UPDATE mm_purchase_order h SET tax_included = true
        WHERE EXISTS (SELECT 1 FROM mm_purchase_order_line l JOIN bc_tax_code t ON t.id = l.tax_code_id
                      WHERE l.purchase_order_id = h.id AND t.price_included);
        UPDATE mm_goods_receipt h SET tax_included = true
        WHERE EXISTS (SELECT 1 FROM mm_goods_receipt_line l JOIN bc_tax_code t ON t.id = l.tax_code_id
                      WHERE l.goods_receipt_id = h.id AND t.price_included);
        UPDATE mm_supplier_invoice h SET tax_included = true
        WHERE EXISTS (SELECT 1 FROM mm_supplier_invoice_line l JOIN bc_tax_code t ON t.id = l.tax_code_id
                      WHERE l.supplier_invoice_id = h.id AND t.price_included);
    END IF;
END $$;

ALTER TABLE bc_tax_code DROP COLUMN IF EXISTS price_included;
