-- Demo exchange rates for the exchange rate screen (--demo only, TASK-BC-048). Fictional rates only.
-- KRW gets one rate (USD per 1 KRW, SD-BR-907) on each of 2026-12-01 to 2026-12-05, so the screen lists rows of the last year
-- newest first (SD-BR-908) and a document dated in that week takes its rate (BC-BR-412). The company is the column default.
-- It runs once: nothing is added when the default company has rates already, KRW is missing or KRW is its base currency.
-- An applied script is not changed. More demo data goes into a new script.

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM bc_currency WHERE currency_code = 'KRW')
       OR EXISTS (SELECT 1 FROM bc_company WHERE id = sys_default_company_id() AND base_currency_code = 'KRW')
       OR EXISTS (SELECT 1 FROM bc_exchange_rate WHERE company_id IS NOT DISTINCT FROM sys_default_company_id()) THEN
        RETURN;
    END IF;

    INSERT INTO bc_exchange_rate (rate_dt, currency_code, rate, created_by, updated_by)
    VALUES
        (DATE '2026-12-01', 'KRW', 0.0007380000, 'system', 'system'),
        (DATE '2026-12-02', 'KRW', 0.0007395000, 'system', 'system'),
        (DATE '2026-12-03', 'KRW', 0.0007410000, 'system', 'system'),
        (DATE '2026-12-04', 'KRW', 0.0007400000, 'system', 'system'),
        (DATE '2026-12-05', 'KRW', 0.0007420000, 'system', 'system');
END $$;
