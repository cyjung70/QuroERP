-- Company billing setting as the default billing flow of new customers (BC-BR-316, TASK-CORE-026)
--   bc_company.billing_mode becomes default_billing_flow: WITH_SHIPMENT -> SHIP_AND_BILL, SEPARATE -> SHIP_THEN_BILL,
--   and BILL_THEN_SHIP is allowed too. It can change at any time; existing customers, orders, shipments and invoices keep
--   their own billing_flow.
-- sd_shipment.billing_flow (SD-BR-174) already exists since 0412: every shipment there got its flow when it was saved
-- (migrated shipments are SHIP_AND_BILL), so existing rows are not touched here.

ALTER TABLE bc_company DROP CONSTRAINT IF EXISTS ck_bc_company_billing_mode;
ALTER TABLE bc_company RENAME COLUMN billing_mode TO default_billing_flow;
UPDATE bc_company
SET default_billing_flow = CASE default_billing_flow WHEN 'SEPARATE' THEN 'SHIP_THEN_BILL' ELSE 'SHIP_AND_BILL' END
WHERE default_billing_flow NOT IN ('SHIP_AND_BILL', 'SHIP_THEN_BILL', 'BILL_THEN_SHIP');
ALTER TABLE bc_company
    ALTER COLUMN default_billing_flow SET DEFAULT 'SHIP_AND_BILL',
    ADD CONSTRAINT ck_bc_company_default_billing_flow
        CHECK (default_billing_flow IN ('SHIP_AND_BILL', 'SHIP_THEN_BILL', 'BILL_THEN_SHIP'));
