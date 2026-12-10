-- No-op. This script (TASK-MM-011) shares its number with 0744_seed_company_menu_code_all_companies and was written before 0745,
-- so its INSERT named no company and fails on a database whose company_id is NOT NULL. The file keeps its name because a
-- database has already applied it (the migration journal records scripts by name), and that database keeps the rows it made.
-- 0749_seed_sys_menu_stock_count_all_companies adds the stock count menu for every company in its place.

SELECT 1;
