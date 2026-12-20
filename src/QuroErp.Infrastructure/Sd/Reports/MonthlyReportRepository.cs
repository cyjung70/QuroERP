using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the monthly report (SD-UC-043). Every read is the signed-in company's.</summary>
internal sealed class MonthlyReportRepository : IMonthlyReportRepository
{
    // SD-BR-811: the flow amounts of the period, item as MonthlyItem. Invoices (1) and Credit Memos (2, negative) by document date, not
    // void, with their stored base total. Credit Memo amounts applied to invoices (3) by the line date, in the share of the Credit
    // Memo's base total. Goods receipts of items (4) with their base total (a void one has total 0, MM-BR-105). Payments (6) with what
    // was paid (pay_amt, MM-BR-958) and receipts (9) with their total, each at its exchange rate
    private const string SelectFlows = """
        SELECT CASE WHEN s.type = 'CM' THEN 2 ELSE 1 END AS item, s.dn_dt AS dt, coalesce(s.tot_dn_amt, 0) AS amount,
               coalesce(s.tot_dn_amt, 0) AS tot_amt, coalesce(s.tot_base_amt, 0) AS tot_base_amt, s.exchange_rate
        FROM sd_sales_invoice s
        WHERE s.company_id = @CompanyId AND s.dn_dt BETWEEN @From AND @To AND s.type IN ('IV', 'CM')
          AND coalesce(s.status, '') <> 'VO'
        UNION ALL
        SELECT 3, cc.cls_dt, cc.cls_amt, coalesce(m.tot_dn_amt, 0), coalesce(m.tot_base_amt, 0), m.exchange_rate
        FROM sd_cm_clear cc
        JOIN sd_sales_invoice m ON m.id = cc.credit_memo_id AND m.company_id = cc.company_id
        WHERE cc.company_id = @CompanyId AND cc.cls_dt BETWEEN @From AND @To AND coalesce(m.status, '') <> 'VO'
        UNION ALL
        SELECT 4, g.gr_dt, coalesce(g.tot_gr_amt, 0), coalesce(g.tot_gr_amt, 0), g.tot_base_amt, g.exchange_rate
        FROM mm_goods_receipt g
        WHERE g.company_id = @CompanyId AND g.gr_dt BETWEEN @From AND @To AND coalesce(g.type, 'ITEM') = 'ITEM'
          AND coalesce(g.tot_gr_amt, 0) <> 0 AND g.confirm_status = 'CF'
        UNION ALL
        SELECT 6, a.cls_dt, a.pay_amt, 0, 0, a.exchange_rate
        FROM mm_ap_payment a
        WHERE a.company_id = @CompanyId AND a.cls_dt BETWEEN @From AND @To
        UNION ALL
        SELECT 9, r.cls_dt, r.total_amt, 0, 0, r.exchange_rate
        FROM sd_ar_receipt r
        WHERE r.company_id = @CompanyId AND r.cls_dt BETWEEN @From AND @To
        """;

    // SD-BR-811: the inventory amount of each month, the sum of its monthly inventory rows
    private const string SelectInventory = """
        SELECT m.year_month, sum(m.bal_amt) AS bal_amt
        FROM mm_monthly_inventory m
        WHERE m.company_id = @CompanyId AND m.year_month BETWEEN @FromYearMonth AND @ToYearMonth
        GROUP BY m.year_month
        ORDER BY m.year_month
        """;

    public async Task<IReadOnlyList<MonthlyFlow>> FindFlowsAsync(
        DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. (await transaction.Connection!.QueryAsync<(int Item, DateOnly Dt, decimal Amount, decimal TotAmt, decimal TotBaseAmt, decimal ExchangeRate)>(
            new CommandDefinition(SelectFlows, new { CompanyId = companyId, From = fromDt, To = toDt }, transaction, cancellationToken: cancellationToken)))
            .Select(r => new MonthlyFlow((MonthlyItem)r.Item, r.Dt, r.Amount, r.TotAmt, r.TotBaseAmt, r.ExchangeRate))];

    public async Task<IReadOnlyList<MonthlyInventory>> FindInventoryAsync(
        string fromYearMonth, string toYearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<MonthlyInventory>(new CommandDefinition(
            SelectInventory, new { CompanyId = companyId, FromYearMonth = fromYearMonth, ToYearMonth = toYearMonth }, transaction,
            cancellationToken: cancellationToken))];
}
