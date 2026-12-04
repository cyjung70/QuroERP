-- Items, barcodes and alternate item groups per company (TASK-CORE-095, database.md "회사 키", item.md, item-barcode.md,
-- alternate-item.md). 0424 added (company_id, ...) keys next to the old one-column keys, so a second company could not use an
-- item code, barcode or alternate group code the first company has. This script drops the one-column keys; only the company
-- keys remain. As in 0425 to 0428, they count NULL companies as equal, so rows written before the first company exists (Schema
-- and Seed of a new installation) cannot be duplicated either.
-- Sales and purchase prices (price group, item), set components (set item, component) and lots (item, lot number) keep their
-- keys: the item sets the company.

ALTER TABLE bc_item DROP CONSTRAINT uq_bc_item_item_cd;
ALTER TABLE bc_item DROP CONSTRAINT uq_bc_item_company_id_item_cd;
ALTER TABLE bc_item ADD CONSTRAINT uq_bc_item_company_id_item_cd UNIQUE NULLS NOT DISTINCT (company_id, item_cd);

-- A barcode belongs to one item of the company (MM-BR-817)
DROP INDEX uq_bc_item_upc_code;
DROP INDEX ux_bc_item_company_id_upc_code;
CREATE UNIQUE INDEX ux_bc_item_company_id_upc_code ON bc_item (company_id, upc_code) NULLS NOT DISTINCT WHERE upc_code IS NOT NULL;

ALTER TABLE bc_alternate_item_group DROP CONSTRAINT uq_bc_alternate_item_group_alt_item_group_cd;
ALTER TABLE bc_alternate_item_group DROP CONSTRAINT uq_bc_alternate_item_group_company_id_alt_item_group_cd;
ALTER TABLE bc_alternate_item_group ADD CONSTRAINT uq_bc_alternate_item_group_company_id_alt_item_group_cd
    UNIQUE NULLS NOT DISTINCT (company_id, alt_item_group_cd);
