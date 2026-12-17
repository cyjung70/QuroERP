using System.Data;
using Dapper;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Infrastructure.Mm.Reports;

/// <summary>Reads of the KR purchase VAT report (MM-UC-029). Every read is the signed-in company's.</summary>
internal sealed class VatPurchaseRepository : IVatPurchaseRepository
{
    // MM-BR-982: the VAT lines of the supplier invoices and Debit Memos dated in the period, not void. The business place is the
    // document's (BC-BR-320); goods receipt lines (expected tax) are not read
    private const string SelectLines = """
        SELECT s.id AS invoice_id, s.type, s.business_place_id, p.business_place_name, p.business_reg_no AS business_place_reg_no,
               s.vendor_id, v.v_name, v.business_reg_no AS vendor_reg_no, s.exchange_rate, t.tax_kind, l.supply_amt, l.tax_amt,
               l.deductible
        FROM mm_supplier_invoice s
        JOIN mm_supplier_invoice_line l ON l.supplier_invoice_id = s.id AND l.company_id = s.company_id
        JOIN bc_tax_code t ON t.id = l.tax_code_id AND t.company_id = s.company_id
        JOIN bc_vendor v ON v.id = s.vendor_id AND v.company_id = s.company_id
        JOIN bc_business_place p ON p.id = s.business_place_id AND p.company_id = s.company_id
        WHERE s.company_id = @CompanyId
          AND s.confirm_status = 'CF'
          AND s.status <> 'VO'
          AND s.invoice_dt BETWEEN @From AND @To
          AND (@VendorId::bigint IS NULL OR s.vendor_id = @VendorId)
          AND t.tax_kind IN ('VAT_STANDARD', 'VAT_ZERO', 'VAT_EXEMPT')
        ORDER BY s.id, l.seq
        """;

    private const string SelectVendorName = "SELECT v_name FROM bc_vendor WHERE id = @VendorId AND company_id = @CompanyId";

    public async Task<IReadOnlyList<VatPurchaseLine>> FindLinesAsync(
        VatPurchaseFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<VatPurchaseLine>(new CommandDefinition(
            SelectLines, new { CompanyId = companyId, filter.From, filter.To, filter.VendorId }, transaction,
            cancellationToken: cancellationToken))];

    public Task<string?> FindVendorNameAsync(long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            SelectVendorName, new { VendorId = vendorId, CompanyId = companyId }, transaction, cancellationToken: cancellationToken));
}
