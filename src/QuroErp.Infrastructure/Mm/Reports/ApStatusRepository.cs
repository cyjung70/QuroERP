using System.Data;
using Dapper;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Infrastructure.Mm.Reports;

/// <summary>Reads of the AP status report (MM-UC-022). Every read is the signed-in company's.</summary>
internal sealed class ApStatusRepository : IApStatusRepository
{
    // MM-BR-971: the supplier invoices and Debit Memos dated on or before the as-of date, not void
    private const string Documents = """
        FROM mm_supplier_invoice s
        JOIN bc_vendor v ON v.id = s.vendor_id AND v.company_id = s.company_id
        WHERE s.company_id = @CompanyId
          AND s.confirm_status = 'CF'
          AND s.status <> 'VO'
          AND s.invoice_dt <= @AsOf
        """;

    private const string SelectDocuments = $"""
        SELECT s.id, s.vendor_id, v.v_name AS vendor_name, s.type, s.invoice_no, s.ref_no, s.invoice_dt, s.due_dt, s.tot_amt,
               s.tot_base_amt, s.currency_code
        {Documents}
        ORDER BY s.id
        """;

    // MM-BR-971: each payment line by its own date
    private const string SelectClearings = $"""
        SELECT x.supplier_invoice_id AS document_id, x.cls_dt, x.cls_amt AS amount
        FROM mm_ap_clear x
        WHERE x.company_id = @CompanyId AND x.cls_dt <= @AsOf AND x.supplier_invoice_id IN (SELECT s.id {Documents})
        """;

    public async Task<IReadOnlyList<ApStatusDocument>> FindDocumentsAsync(
        DateOnly asOf, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ApStatusDocument>(
            new CommandDefinition(SelectDocuments, new { CompanyId = companyId, AsOf = asOf }, transaction, cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<ApStatusClearing>> FindClearingsAsync(
        DateOnly asOf, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. (await transaction.Connection!.QueryAsync<(long DocumentId, DateOnly ClsDt, decimal Amount)>(
            new CommandDefinition(SelectClearings, new { CompanyId = companyId, AsOf = asOf }, transaction, cancellationToken: cancellationToken)))
            .Select(r => new ApStatusClearing(r.DocumentId, r.ClsDt, r.Amount))];
}
