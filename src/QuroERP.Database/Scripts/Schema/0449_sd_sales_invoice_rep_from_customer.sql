-- sd_sales_invoice: a SHIP_AND_BILL shipment without a sales order made its invoice without a sales rep (SD-BR-167,
-- TASK-CORE-129). The invoice requires one, so such an invoice could not be changed and was left out of the sales by rep report.
-- Existing invoices without a rep take their customer's rep. Running it again changes nothing.
UPDATE sd_sales_invoice s
SET rep = c.rep
FROM bc_customer c
WHERE c.id = s.customer_id
  AND c.company_id = s.company_id
  AND (s.rep IS NULL OR btrim(s.rep) = '')
  AND c.rep IS NOT NULL
  AND btrim(c.rep) <> '';
