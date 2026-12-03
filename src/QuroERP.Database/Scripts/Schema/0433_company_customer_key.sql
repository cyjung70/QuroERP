-- Customers per company (TASK-CORE-099, database.md "회사 키", customer.md). 0424 added the (company_id, c_name) key next to the
-- old one-column key, so a second company could not use a customer name the first company has. This script drops the
-- one-column key and makes the company key count NULL companies as equal, as in 0432 for vendors, so rows written before the
-- first company exists (Schema and Seed of a new installation) cannot be duplicated either.

-- The customer name is the customer code
ALTER TABLE bc_customer DROP CONSTRAINT uq_bc_customer_c_name;
ALTER TABLE bc_customer DROP CONSTRAINT uq_bc_customer_company_id_c_name;
ALTER TABLE bc_customer ADD CONSTRAINT uq_bc_customer_company_id_c_name UNIQUE NULLS NOT DISTINCT (company_id, c_name);
