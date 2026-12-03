-- Vendors and warehouses per company (TASK-CORE-096, database.md "회사 키", vendor.md, warehouse.md, location.md). 0424 added
-- (company_id, ...) keys next to the old one-column vendor key, so a second company could not use a vendor name the first
-- company has; 0431 already dropped the one-column warehouse keys. This script drops the vendor key and makes the company keys
-- count NULL companies as equal, as in 0425 to 0429, so rows written before the first company exists (Schema and Seed of a new
-- installation) cannot be duplicated either.
-- Locations keep their key (warehouse, Location code): the warehouse sets the company.

-- MM-BR-852: the vendor name is the vendor code
ALTER TABLE bc_vendor DROP CONSTRAINT uq_bc_vendor_v_name;
ALTER TABLE bc_vendor DROP CONSTRAINT uq_bc_vendor_company_id_v_name;
ALTER TABLE bc_vendor ADD CONSTRAINT uq_bc_vendor_company_id_v_name UNIQUE NULLS NOT DISTINCT (company_id, v_name);

ALTER TABLE bc_warehouse DROP CONSTRAINT uq_bc_warehouse_company_id_warehouse_code;
ALTER TABLE bc_warehouse ADD CONSTRAINT uq_bc_warehouse_company_id_warehouse_code UNIQUE NULLS NOT DISTINCT (company_id, warehouse_code);

-- MM-BR-702 and MM-BR-709: one default warehouse and one consignment warehouse per company
DROP INDEX ux_bc_warehouse_company_id_is_default;
CREATE UNIQUE INDEX ux_bc_warehouse_company_id_is_default ON bc_warehouse (company_id, is_default) NULLS NOT DISTINCT WHERE is_default;
DROP INDEX ux_bc_warehouse_company_id_warehouse_type;
CREATE UNIQUE INDEX ux_bc_warehouse_company_id_warehouse_type ON bc_warehouse (company_id, warehouse_type) NULLS NOT DISTINCT
    WHERE warehouse_type = 'CONSIGNMENT';
