using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the AR aging report (SD-UC-032, SD-UC-033). Every read is the signed-in company's.</summary>
internal sealed class ArAgingRepository : IArAgingRepository
{
    // SD-BR-801: the invoices and Credit Memos dated on or before the as-of date, not void
    private const string Documents = """
        FROM sd_sales_invoice s
        JOIN bc_customer c ON c.id = s.customer_id AND c.company_id = s.company_id
        WHERE s.company_id = @CompanyId
          AND coalesce(s.status, '') <> 'VO'
          AND s.dn_dt <= @AsOf
          AND (@CurrencyCode::varchar IS NULL OR s.currency_code = @CurrencyCode)
          AND (@CustomerId::bigint IS NULL OR s.customer_id = @CustomerId)
        """;

    private const string SelectDocuments = $"""
        SELECT s.id, s.customer_id, c.c_name AS customer_name, coalesce(s.type, '') AS type, s.dn_no, s.dn_dt, s.due_dt,
               coalesce(s.tot_dn_amt, 0) AS tot_amt, coalesce(s.tot_base_amt, 0) AS tot_base_amt, s.currency_code
        {Documents}
        ORDER BY s.id
        """;

    // SD-BR-801, SD-BR-257: each clearing line by its own date. Kind 0 receipt line (amount + discount), 1 Credit Memo applied to
    // the invoice, 2 the Credit Memo's own applied amount (ArClearingKind)
    private const string SelectClearings = $"""
        SELECT x.sales_invoice_id AS document_id, 0 AS kind, x.cls_dt, x.cls_amt + x.dc_amt AS amount
        FROM sd_ar_clear x
        WHERE x.company_id = @CompanyId AND x.cls_dt <= @AsOf AND x.sales_invoice_id IN (SELECT s.id {Documents})
        UNION ALL
        SELECT a.sales_invoice_id, 1, cc.cls_dt, cc.cls_amt
        FROM sd_cm_clear cc
        JOIN sd_cm_apply a ON a.id = cc.cm_apply_id AND a.company_id = cc.company_id
        WHERE cc.company_id = @CompanyId AND cc.cls_dt <= @AsOf AND a.sales_invoice_id IN (SELECT s.id {Documents})
        UNION ALL
        SELECT cc.credit_memo_id, 2, cc.cls_dt, cc.cls_amt
        FROM sd_cm_clear cc
        WHERE cc.company_id = @CompanyId AND cc.cls_dt <= @AsOf AND cc.credit_memo_id IN (SELECT s.id {Documents})
        """;

    private const string SelectCustomerName = "SELECT c_name FROM bc_customer WHERE id = @CustomerId AND company_id = @CompanyId";

    public async Task<IReadOnlyList<ArAgingDocument>> FindDocumentsAsync(
        ArAgingFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ArAgingDocument>(
            new CommandDefinition(SelectDocuments, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<ArClearing>> FindClearingsAsync(
        ArAgingFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. (await transaction.Connection!.QueryAsync<(long DocumentId, int Kind, DateOnly ClsDt, decimal Amount)>(
            new CommandDefinition(SelectClearings, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken)))
            .Select(r => new ArClearing(r.DocumentId, (ArClearingKind)r.Kind, r.ClsDt, r.Amount))];

    public Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            SelectCustomerName, new { CustomerId = customerId, CompanyId = companyId }, transaction, cancellationToken: cancellationToken));

    private static object Parameters(ArAgingFilter filter, long companyId) =>
        new { CompanyId = companyId, filter.AsOf, filter.CurrencyCode, filter.CustomerId };
}
