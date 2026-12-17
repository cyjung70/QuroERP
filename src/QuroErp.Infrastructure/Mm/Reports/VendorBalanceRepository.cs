using System.Data;
using Dapper;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Infrastructure.Mm.Reports;

/// <summary>Reads of the vendor balance report (MM-UC-016, MM-UC-023). Every read is the signed-in company's.</summary>
internal sealed class VendorBalanceRepository : IVendorBalanceRepository
{
    // MM-BR-975, MM-BR-978: supplier invoices and Debit Memos of the invoice date period, not void, with the stored current paid
    // amount and balance (MM-BR-755). The rules leave out a 0 balance.
    private const string SelectDocuments = """
        SELECT s.id, s.vendor_id, v.v_name AS vendor_name, s.type, s.invoice_no, s.ref_no, s.invoice_dt, s.due_dt, s.tot_amt, s.cls_amt,
               s.bal_amt, s.tot_base_amt, s.currency_code
        FROM mm_supplier_invoice s
        JOIN bc_vendor v ON v.id = s.vendor_id AND v.company_id = s.company_id
        WHERE s.company_id = @CompanyId
          AND s.confirm_status = 'CF'
          AND s.status <> 'VO'
          AND s.invoice_dt BETWEEN @From AND @To
          AND (@VNamePrefix::varchar IS NULL OR starts_with(upper(v.v_name), @VNamePrefix))
          AND (@CurrencyCode::varchar IS NULL OR s.currency_code = @CurrencyCode)
          AND (@VendorIds::bigint[] IS NULL OR s.vendor_id = ANY(@VendorIds))
        ORDER BY s.id
        """;

    private const string SelectVendorNames = """
        SELECT v_name FROM bc_vendor WHERE company_id = @CompanyId AND id = ANY(@VendorIds) ORDER BY v_name, id
        """;

    public async Task<IReadOnlyList<VendorBalanceDocument>> FindDocumentsAsync(
        VendorBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<VendorBalanceDocument>(new CommandDefinition(
            SelectDocuments,
            new
            {
                CompanyId = companyId,
                filter.From,
                filter.To,
                filter.VNamePrefix,
                filter.CurrencyCode,
                VendorIds = filter.VendorIds?.ToArray(),
            },
            transaction,
            cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<string>> FindVendorNamesAsync(
        IReadOnlyList<long> vendorIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<string>(new CommandDefinition(
            SelectVendorNames, new { CompanyId = companyId, VendorIds = vendorIds.ToArray() }, transaction,
            cancellationToken: cancellationToken))];
}
