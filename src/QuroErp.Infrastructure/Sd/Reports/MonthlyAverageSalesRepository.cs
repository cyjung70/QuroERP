using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the monthly average sales report (SD-UC-023, SD-UC-024). Every read is the signed-in company's.</summary>
internal sealed class MonthlyAverageSalesRepository : IMonthlyAverageSalesRepository
{
    // SD-BR-951: item lines of invoices and Credit Memos dated in the period, not void; every item type counts. A Credit Memo line
    // is stored negative, so it takes its qty and amount off
    private const string SelectLines = """
        SELECT s.dn_dt, l.item_id, i.item_cd, i.item_name, i.class, coalesce(l.dn_qty, 0) AS dn_qty, l.supply_amt,
               coalesce(l.dn_amt, 0) AS dn_amt, s.currency_code, s.exchange_rate
        FROM sd_sales_invoice_line l
        JOIN sd_sales_invoice s ON s.id = l.sales_invoice_id AND s.company_id = l.company_id
        JOIN bc_item i ON i.id = l.item_id AND i.company_id = l.company_id
        WHERE l.company_id = @CompanyId
          AND coalesce(s.status, '') <> 'VO'
          AND s.dn_dt BETWEEN @From AND @To
          AND (@ItemClass::varchar IS NULL OR i.class = @ItemClass)
        ORDER BY s.dn_dt, l.id
        """;

    // SD-BR-967: the first invoice, not void, counts the days of the average; a Credit Memo is not an invoice
    private const string SelectFirstInvoiceDate = """
        SELECT min(s.dn_dt)
        FROM sd_sales_invoice s
        WHERE s.company_id = @CompanyId
          AND coalesce(s.status, '') <> 'VO'
          AND coalesce(s.type, '') <> 'CM'
          AND s.dn_dt <= @To
        """;

    public async Task<IReadOnlyList<MonthlyAverageSalesLine>> FindLinesAsync(
        DateOnly fromDt, DateOnly toDt, string? itemClass, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<MonthlyAverageSalesLine>(new CommandDefinition(
            SelectLines, new { CompanyId = companyId, From = fromDt, To = toDt, ItemClass = itemClass }, transaction,
            cancellationToken: cancellationToken))];

    public Task<DateOnly?> FindFirstInvoiceDateAsync(DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleAsync<DateOnly?>(new CommandDefinition(
            SelectFirstInvoiceDate, new { CompanyId = companyId, To = toDt }, transaction, cancellationToken: cancellationToken));
}
