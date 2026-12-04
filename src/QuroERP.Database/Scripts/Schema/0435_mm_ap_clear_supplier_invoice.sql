-- Payment lines clear supplier invoices and Debit Memos, not goods receipts (TASK-MM-030, MM-BR-953, database-tables/MM.md
-- mm_ap_clear). An old line names a goods receipt that cannot be turned into an invoice, so the script stops if any line exists:
-- no API wrote payments before this one.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM mm_ap_clear) THEN
        RAISE EXCEPTION 'mm_ap_clear has rows that name goods receipts; payment lines must name supplier invoices (MM-BR-953)';
    END IF;
END $$;

ALTER TABLE mm_ap_clear DROP CONSTRAINT fk_mm_ap_clear_goods_receipt_id;
ALTER TABLE mm_ap_clear DROP CONSTRAINT uq_mm_ap_clear_ap_payment_id_goods_receipt_id;
DROP INDEX ix_mm_ap_clear_goods_receipt_id;

ALTER TABLE mm_ap_clear RENAME COLUMN goods_receipt_id TO supplier_invoice_id;
ALTER TABLE mm_ap_clear ALTER COLUMN supplier_invoice_id SET NOT NULL;
ALTER TABLE mm_ap_clear
    ADD CONSTRAINT fk_mm_ap_clear_supplier_invoice_id FOREIGN KEY (supplier_invoice_id) REFERENCES mm_supplier_invoice (id),
    ADD CONSTRAINT uq_mm_ap_clear_ap_payment_id_supplier_invoice_id UNIQUE (ap_payment_id, supplier_invoice_id);
CREATE INDEX ix_mm_ap_clear_supplier_invoice_id ON mm_ap_clear (supplier_invoice_id);
