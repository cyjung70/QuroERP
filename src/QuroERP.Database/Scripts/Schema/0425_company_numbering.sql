-- Document numbers per company (TASK-CORE-089, SD-BR-006, database.md "회사 키" 채번).
-- Each company counts its own numbers: the counter is (company_id, trans_type, period) and a document number is unique per
-- company, so two companies both start at 1 in the same month. 0424 added the company keys next to the old one-column keys;
-- this script drops the old keys of the counter and of the document numbers. Other old keys stay until TASK-CORE-102.
-- The counter key and the Pallet, purchase order and sales order number keys treat NULL companies as equal, so rows written
-- before the first company exists (Demo of a new installation) cannot be duplicated either: Demo 0910 and 0913 write the
-- counter, and Demo 0917, 0919 and 0920 write those documents, with ON CONFLICT on these keys.

ALTER TABLE sys_document_number DROP CONSTRAINT uq_sys_document_number_trans_type_period;
ALTER TABLE sys_document_number DROP CONSTRAINT uq_sys_document_number_company_id_trans_type_period;
ALTER TABLE sys_document_number
    ADD CONSTRAINT uq_sys_document_number_company_id_trans_type_period UNIQUE NULLS NOT DISTINCT (company_id, trans_type, period);

ALTER TABLE mm_ap_payment DROP CONSTRAINT uq_mm_ap_payment_cls_ap_no;
ALTER TABLE mm_assembly DROP CONSTRAINT uq_mm_assembly_assembly_no;
ALTER TABLE mm_goods_issue DROP CONSTRAINT uq_mm_goods_issue_gi_no;
ALTER TABLE mm_goods_movement DROP CONSTRAINT uq_mm_goods_movement_document_no;
ALTER TABLE mm_goods_receipt DROP CONSTRAINT uq_mm_goods_receipt_gr_no;
ALTER TABLE mm_goods_return DROP CONSTRAINT uq_mm_goods_return_ret_no;
ALTER TABLE mm_pallet DROP CONSTRAINT uq_mm_pallet_pallet_no;
ALTER TABLE mm_pallet DROP CONSTRAINT uq_mm_pallet_company_id_pallet_no;
ALTER TABLE mm_pallet ADD CONSTRAINT uq_mm_pallet_company_id_pallet_no UNIQUE NULLS NOT DISTINCT (company_id, pallet_no);
ALTER TABLE mm_purchase_order DROP CONSTRAINT uq_mm_purchase_order_po_no;
ALTER TABLE mm_purchase_order DROP CONSTRAINT uq_mm_purchase_order_company_id_po_no;
ALTER TABLE mm_purchase_order ADD CONSTRAINT uq_mm_purchase_order_company_id_po_no UNIQUE NULLS NOT DISTINCT (company_id, po_no);
ALTER TABLE mm_purchase_simulation DROP CONSTRAINT uq_mm_purchase_simulation_ps_no;
ALTER TABLE mm_stock_count DROP CONSTRAINT uq_mm_stock_count_ct_no;
ALTER TABLE mm_stock_transfer DROP CONSTRAINT uq_mm_stock_transfer_transfer_no;
ALTER TABLE mm_supplier_invoice DROP CONSTRAINT uq_mm_supplier_invoice_invoice_no;
ALTER TABLE mm_unplanned_receipt DROP CONSTRAINT uq_mm_unplanned_receipt_ur_no;
ALTER TABLE sd_ar_receipt DROP CONSTRAINT uq_sd_ar_receipt_cls_ar_no;
ALTER TABLE sd_mrp_run DROP CONSTRAINT uq_sd_mrp_run_mrp_no;
ALTER TABLE sd_production_result DROP CONSTRAINT uq_sd_production_result_prod_no;
ALTER TABLE sd_sales_invoice DROP CONSTRAINT uq_sd_sales_invoice_dn_no;
ALTER TABLE sd_sales_order DROP CONSTRAINT uq_sd_sales_order_so_no;
ALTER TABLE sd_sales_order DROP CONSTRAINT uq_sd_sales_order_company_id_so_no;
ALTER TABLE sd_sales_order ADD CONSTRAINT uq_sd_sales_order_company_id_so_no UNIQUE NULLS NOT DISTINCT (company_id, so_no);
ALTER TABLE sd_shipment DROP CONSTRAINT uq_sd_shipment_ship_no;
