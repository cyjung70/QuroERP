using System.Data;
using Dapper;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Infrastructure.Mm.Reports;

/// <summary>Reads of the vendor transaction report (MM-UC-027). Every read is the signed-in company's.</summary>
internal sealed class VendorTransactionRepository : IVendorTransactionRepository
{
    private const string SelectVendorName = "SELECT v_name FROM bc_vendor WHERE id = @VendorId AND company_id = @CompanyId";

    // MM-BR-976: the vendor's documents dated in the period. A cancelled purchase order (CN), a void goods receipt (total 0,
    // MM-BR-105), an expense receipt (not in the MVP) and a void supplier invoice or Debit Memo (VO) are left out. The payment
    // amount is what was paid (pay_amt, MM-BR-958)
    private const string SelectDocuments = """
        SELECT 'PO' AS trans_type, p.id AS document_id, p.po_no AS trans_no, p.po_dt AS trans_dt, coalesce(p.tot_po_amt, 0) AS amount,
               p.currency_code
        FROM mm_purchase_order p
        WHERE p.company_id = @CompanyId AND p.vendor_id = @VendorId AND p.po_dt BETWEEN @From AND @To
          AND coalesce(p.status, '') <> 'CN'
        UNION ALL
        SELECT 'GR', g.id, g.gr_no, g.gr_dt, coalesce(g.tot_gr_amt, 0), g.currency_code
        FROM mm_goods_receipt g
        WHERE g.company_id = @CompanyId AND g.vendor_id = @VendorId AND g.gr_dt BETWEEN @From AND @To
          AND coalesce(g.type, 'ITEM') = 'ITEM' AND coalesce(g.tot_gr_amt, 0) <> 0 AND g.confirm_status = 'CF'
        UNION ALL
        SELECT CASE WHEN s.type = 'DM' THEN 'VR' ELSE 'SI' END, s.id, s.invoice_no, s.invoice_dt, s.tot_amt, s.currency_code
        FROM mm_supplier_invoice s
        WHERE s.company_id = @CompanyId AND s.vendor_id = @VendorId AND s.invoice_dt BETWEEN @From AND @To
          AND s.status <> 'VO' AND s.confirm_status = 'CF'
        UNION ALL
        SELECT 'PY', a.id, a.cls_ap_no, a.cls_dt, a.pay_amt, a.currency_code
        FROM mm_ap_payment a
        WHERE a.company_id = @CompanyId AND a.vendor_id = @VendorId AND a.cls_dt BETWEEN @From AND @To
        """;

    public Task<string?> FindVendorNameAsync(long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            SelectVendorName, new { VendorId = vendorId, CompanyId = companyId }, transaction, cancellationToken: cancellationToken));

    public async Task<IReadOnlyList<VendorTransaction>> FindAsync(
        VendorTransactionFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<VendorTransaction>(new CommandDefinition(
            SelectDocuments, new { CompanyId = companyId, filter.VendorId, filter.From, filter.To }, transaction,
            cancellationToken: cancellationToken))];
}
