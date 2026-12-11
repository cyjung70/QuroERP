using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the US Sales Tax report (SD-UC-049). Every read is the signed-in company's.</summary>
internal sealed class SalesTaxRepository : ISalesTaxRepository
{
    // SD-BR-982: the Sales Tax lines (taxable and exempt) of the invoices and Credit Memos dated in the period, not void (a migrated
    // document without a date counts from its creation, as on the invoice screen). The tax area is the line tax code's
    private const string SelectLines = """
        SELECT s.id AS invoice_id, s.type, t.tax_kind, t.tax_area_id, a.tax_area_code, a.tax_area_name, a.state_code AS tax_area_state_code,
               s.ship_state, s.tax_exemption_cert_no, s.exchange_rate, l.supply_amt, l.tax_amt
        FROM sd_sales_invoice s
        JOIN sd_sales_invoice_line l ON l.sales_invoice_id = s.id AND l.company_id = s.company_id
        JOIN bc_tax_code t ON t.id = l.tax_code_id AND t.company_id = s.company_id
        LEFT JOIN bc_tax_area a ON a.id = t.tax_area_id AND a.company_id = s.company_id
        WHERE s.company_id = @CompanyId
          AND coalesce(s.status, '') <> 'VO'
          AND coalesce(s.dn_dt, s.created_at::date) BETWEEN @From AND @To
          AND t.tax_kind IN ('SALES_TAX', 'SALES_TAX_EXEMPT')
        ORDER BY s.id, l.seq
        """;

    private const string SelectTaxAreaName = """
        SELECT tax_area_code || ' ' || tax_area_name FROM bc_tax_area WHERE id = @TaxAreaId AND company_id = @CompanyId
        """;

    public async Task<IReadOnlyList<SalesTaxLine>> FindLinesAsync(
        SalesTaxFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<SalesTaxLine>(new CommandDefinition(
            SelectLines, new { CompanyId = companyId, filter.From, filter.To }, transaction, cancellationToken: cancellationToken))];

    public Task<string?> FindTaxAreaNameAsync(long taxAreaId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            SelectTaxAreaName, new { TaxAreaId = taxAreaId, CompanyId = companyId }, transaction, cancellationToken: cancellationToken));
}
