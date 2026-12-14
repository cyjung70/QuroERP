-- VAT included or excluded moves from the tax code to the document header (TASK-CORE-079, BC-BR-504, BC-BR-549, BC-BR-550,
-- BC-BR-555). Documents get tax_included (false = VAT excluded; sd_quotation has it from 0440); customers and vendors get a
-- default that may be empty (then bc_company.tax_included_default of 0441 applies). Returns keep no flag (BC-BR-553).
-- Before the tax code flag goes, a document whose taxed lines (rate > 0) all use price-included codes becomes tax_included;
-- saved prices and amounts stay. A document that mixes both stops the migration and nothing changes: the message lists its type,
-- company and number.
-- An applied script is not changed. Later changes go into a new script.

ALTER TABLE sd_sales_order ADD COLUMN IF NOT EXISTS tax_included boolean NOT NULL DEFAULT false;
ALTER TABLE sd_sales_invoice ADD COLUMN IF NOT EXISTS tax_included boolean NOT NULL DEFAULT false;
ALTER TABLE mm_purchase_order ADD COLUMN IF NOT EXISTS tax_included boolean NOT NULL DEFAULT false;
ALTER TABLE mm_goods_receipt ADD COLUMN IF NOT EXISTS tax_included boolean NOT NULL DEFAULT false;
ALTER TABLE mm_supplier_invoice ADD COLUMN IF NOT EXISTS tax_included boolean NOT NULL DEFAULT false;

-- Partner defaults (NULL = use the company default)
ALTER TABLE bc_customer ADD COLUMN IF NOT EXISTS tax_included boolean;
ALTER TABLE bc_vendor ADD COLUMN IF NOT EXISTS tax_included boolean;

-- One row per document with taxed lines: whether they are all price included, or mixed
CREATE TEMPORARY TABLE tmp_vat_document ON COMMIT DROP AS
    SELECT doc_type, company_id, doc_no, doc_id, bool_and(price_included) AS included,
           bool_or(price_included) AND NOT bool_and(price_included) AS mixed
    FROM (
        SELECT 'quotation' AS doc_type, h.company_id, h.quotation_no AS doc_no, h.id AS doc_id, t.price_included
        FROM sd_quotation h JOIN sd_quotation_line l ON l.quotation_id = h.id JOIN bc_tax_code t ON t.id = l.tax_code_id
        WHERE t.rate > 0
        UNION ALL
        SELECT 'sales order' AS doc_type, h.company_id, h.so_no AS doc_no, h.id AS doc_id, t.price_included
        FROM sd_sales_order h JOIN sd_sales_order_line l ON l.sales_order_id = h.id JOIN bc_tax_code t ON t.id = l.tax_code_id
        WHERE t.rate > 0
        UNION ALL
        SELECT 'sales invoice' AS doc_type, h.company_id, h.dn_no AS doc_no, h.id AS doc_id, t.price_included
        FROM sd_sales_invoice h JOIN sd_sales_invoice_line l ON l.sales_invoice_id = h.id JOIN bc_tax_code t ON t.id = l.tax_code_id
        WHERE t.rate > 0
        UNION ALL
        SELECT 'purchase order' AS doc_type, h.company_id, h.po_no AS doc_no, h.id AS doc_id, t.price_included
        FROM mm_purchase_order h JOIN mm_purchase_order_line l ON l.purchase_order_id = h.id JOIN bc_tax_code t ON t.id = l.tax_code_id
        WHERE t.rate > 0
        UNION ALL
        SELECT 'goods receipt' AS doc_type, h.company_id, h.gr_no AS doc_no, h.id AS doc_id, t.price_included
        FROM mm_goods_receipt h JOIN mm_goods_receipt_line l ON l.goods_receipt_id = h.id JOIN bc_tax_code t ON t.id = l.tax_code_id
        WHERE t.rate > 0
        UNION ALL
        SELECT 'supplier invoice' AS doc_type, h.company_id, h.invoice_no AS doc_no, h.id AS doc_id, t.price_included
        FROM mm_supplier_invoice h JOIN mm_supplier_invoice_line l ON l.supplier_invoice_id = h.id JOIN bc_tax_code t ON t.id = l.tax_code_id
        WHERE t.rate > 0
    ) taxed
    GROUP BY doc_type, company_id, doc_no, doc_id;

DO $$
DECLARE
    mixed_documents text;
BEGIN
    SELECT string_agg(format('%s %s (company id %s)', doc_type, doc_no, company_id), ', ' ORDER BY doc_type, company_id, doc_no)
    INTO mixed_documents
    FROM tmp_vat_document WHERE mixed;
    IF mixed_documents IS NOT NULL THEN
        RAISE EXCEPTION 'Documents mix price-included and price-excluded tax codes on their taxed lines (BC-BR-555): %', mixed_documents;
    END IF;

    UPDATE sd_quotation SET tax_included = true WHERE id IN (SELECT doc_id FROM tmp_vat_document WHERE doc_type = 'quotation' AND included);
    UPDATE sd_sales_order SET tax_included = true WHERE id IN (SELECT doc_id FROM tmp_vat_document WHERE doc_type = 'sales order' AND included);
    UPDATE sd_sales_invoice SET tax_included = true WHERE id IN (SELECT doc_id FROM tmp_vat_document WHERE doc_type = 'sales invoice' AND included);
    UPDATE mm_purchase_order SET tax_included = true WHERE id IN (SELECT doc_id FROM tmp_vat_document WHERE doc_type = 'purchase order' AND included);
    UPDATE mm_goods_receipt SET tax_included = true WHERE id IN (SELECT doc_id FROM tmp_vat_document WHERE doc_type = 'goods receipt' AND included);
    UPDATE mm_supplier_invoice SET tax_included = true WHERE id IN (SELECT doc_id FROM tmp_vat_document WHERE doc_type = 'supplier invoice' AND included);
END $$;

ALTER TABLE bc_tax_code DROP COLUMN IF EXISTS price_included;
