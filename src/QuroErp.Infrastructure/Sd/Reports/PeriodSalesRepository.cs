using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the period sales report (SD-UC-019 and the reports merged into it). Every read is the signed-in company's.</summary>
internal sealed class PeriodSalesRepository : IPeriodSalesRepository
{
    // SD-BR-951: invoices and Credit Memos dated in the period, not void; every item type counts
    private const string Documents = """
        FROM sd_sales_invoice s
        JOIN bc_customer c ON c.id = s.customer_id AND c.company_id = s.company_id
        WHERE s.company_id = @CompanyId
          AND coalesce(s.status, '') <> 'VO'
          AND s.dn_dt BETWEEN @From AND @To
        """;

    private const string SelectDocuments = $"""
        SELECT s.id, s.customer_id, c.c_name AS customer_name, c.country, c.state, s.rep, coalesce(s.type, '') AS type, s.dn_dt,
               s.supply_amt, coalesce(s.tot_dn_amt, 0) AS tot_dn_amt, s.currency_code, s.exchange_rate
        {Documents}
        ORDER BY s.id
        """;

    private const string SelectLines = $"""
        SELECT l.id, l.sales_invoice_id, i.class, l.supply_amt, coalesce(l.dn_amt, 0) AS dn_amt
        FROM sd_sales_invoice_line l
        LEFT JOIN bc_item i ON i.id = l.item_id AND i.company_id = l.company_id
        WHERE l.company_id = @CompanyId
          AND l.sales_invoice_id IN (SELECT s.id {Documents})
        ORDER BY l.sales_invoice_id, l.seq
        """;

    public async Task<IReadOnlyList<PeriodSalesDocument>> FindDocumentsAsync(
        DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<PeriodSalesDocument>(new CommandDefinition(
            SelectDocuments, new { CompanyId = companyId, From = fromDt, To = toDt }, transaction, cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<PeriodSalesLine>> FindLinesAsync(
        DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<PeriodSalesLine>(new CommandDefinition(
            SelectLines, new { CompanyId = companyId, From = fromDt, To = toDt }, transaction, cancellationToken: cancellationToken))];
}
