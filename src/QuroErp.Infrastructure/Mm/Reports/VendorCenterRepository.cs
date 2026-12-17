using System.Data;
using Dapper;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Infrastructure.Mm.Reports;

/// <summary>Reads of the vendor center (MM-UC-026). Every read is the signed-in company's.</summary>
internal sealed class VendorCenterRepository : IVendorCenterRepository
{
    // MM-BR-977: the company's vendors whose name starts with the prefix (any case) and of the use flag
    private const string Vendors = """
        FROM bc_vendor v
        WHERE v.company_id = @CompanyId
          AND (@NamePattern::text IS NULL OR v.v_name ILIKE @NamePattern ESCAPE '\')
          AND (@Valid::text IS NULL OR coalesce(v.valid_flag, 'Y') = @Valid)
        """;

    private const string SelectVendors = $"""
        SELECT v.id AS vendor_id, v.v_name, nullif(trim(v.currency_code), '') AS currency_code
        {Vendors}
        ORDER BY v.v_name, v.id
        """;

    // MM-BR-977, MM-BR-971: the current balance (bal_amt) of each supplier invoice and Debit Memo, void ones left out
    private const string SelectInvoices = $"""
        SELECT s.vendor_id, s.type, s.status, s.currency_code, s.bal_amt
        FROM mm_supplier_invoice s
        WHERE s.company_id = @CompanyId
          AND s.confirm_status = 'CF'
          AND s.status <> 'VO'
          AND s.bal_amt <> 0
          AND s.vendor_id IN (SELECT v.id {Vendors})
        ORDER BY s.id
        """;

    public async Task<IReadOnlyList<VendorCenterVendor>> FindVendorsAsync(
        VendorCenterFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<VendorCenterVendor>(
            new CommandDefinition(SelectVendors, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<VendorCenterInvoice>> FindInvoicesAsync(
        VendorCenterFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<VendorCenterInvoice>(
            new CommandDefinition(SelectInvoices, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken))];

    private static object Parameters(VendorCenterFilter filter, long companyId) => new
    {
        CompanyId = companyId,
        NamePattern = filter.NamePrefix is null ? null : EscapeLike(filter.NamePrefix) + "%",
        filter.Valid,
    };

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
