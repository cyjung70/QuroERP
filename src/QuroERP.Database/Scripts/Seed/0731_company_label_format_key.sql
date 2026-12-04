-- Drops the database-wide label type key, so each company has its own label formats (TASK-CORE-090). The company key
--   (company_id, label_type) stays. The drop is here, not in Schema 0431, because Seed 0510 still uses ON CONFLICT (label_type) on
--   a new database and every Schema script runs before Seed. Approved exception: the label format repository moves to the
--   company in TASK-CORE-098.
ALTER TABLE bc_label_format DROP CONSTRAINT IF EXISTS uq_bc_label_format_label_type;
