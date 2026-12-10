using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the KR sales VAT report (SD-UC-050). Every read is the signed-in company's.</summary>
internal sealed class VatSalesRepository : IVatSalesRepository
{
    // SD-BR-983, SD-BR-984: the VAT lines of the invoices and Credit Memos dated in the period, not void (a migrated document without
    // a date counts from its creation, as on the invoice screen). The business place is the document's (BC-BR-320); the item is the
    // one written on the line, else the item master's name or code
    private const string SelectLines = """
        SELECT s.id AS invoice_id, s.type, s.dn_no, coalesce(s.dn_dt, s.created_at::date) AS dn_dt, s.business_place_id,
               p.business_place_name, p.business_reg_no AS business_place_reg_no, s.customer_id, c.c_name, c.tax_party_type,
               c.business_reg_no AS customer_reg_no, c.ceo_name, s.exchange_rate, t.tax_kind,
               coalesce(nullif(l.item_name, ''), i.item_name, i.item_cd) AS item_name, l.supply_amt, l.tax_amt
        FROM sd_sales_invoice s
        JOIN sd_sales_invoice_line l ON l.sales_invoice_id = s.id AND l.company_id = s.company_id
        JOIN bc_tax_code t ON t.id = l.tax_code_id AND t.company_id = s.company_id
        JOIN bc_customer c ON c.id = s.customer_id AND c.company_id = s.company_id
        JOIN bc_business_place p ON p.id = s.business_place_id AND p.company_id = s.company_id
        LEFT JOIN bc_item i ON i.id = l.item_id AND i.company_id = s.company_id
        WHERE s.company_id = @CompanyId
          AND coalesce(s.status, '') <> 'VO'
          AND coalesce(s.dn_dt, s.created_at::date) BETWEEN @From AND @To
          AND (@CustomerId::bigint IS NULL OR s.customer_id = @CustomerId)
          AND t.tax_kind IN ('VAT_STANDARD', 'VAT_ZERO', 'VAT_EXEMPT')
        ORDER BY s.id, l.seq
        """;

    private const string SelectCustomerName = "SELECT c_name FROM bc_customer WHERE id = @CustomerId AND company_id = @CompanyId";

    public async Task<IReadOnlyList<VatSalesLine>> FindLinesAsync(
        VatSalesFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<VatSalesLine>(new CommandDefinition(
            SelectLines, new { CompanyId = companyId, filter.From, filter.To, filter.CustomerId }, transaction,
            cancellationToken: cancellationToken))];

    public Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            SelectCustomerName, new { CustomerId = customerId, CompanyId = companyId }, transaction, cancellationToken: cancellationToken));
}
