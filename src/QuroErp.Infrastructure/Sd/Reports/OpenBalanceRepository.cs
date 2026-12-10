using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the open balance report (SD-UC-041). Every read is the signed-in company's.</summary>
internal sealed class OpenBalanceRepository : IOpenBalanceRepository
{
    // SD-BR-809, SD-BR-308: the customer's invoices and Credit Memos, not void, with a current balance
    private const string Documents = """
        FROM sd_sales_invoice s
        WHERE s.company_id = @CompanyId
          AND s.customer_id = @CustomerId
          AND coalesce(s.status, '') <> 'VO'
          AND coalesce(s.bal_amt, 0) <> 0
          AND (@CurrencyCode::varchar IS NULL OR s.currency_code = @CurrencyCode)
        """;

    private const string SelectDocuments = $"""
        SELECT s.id, coalesce(s.type, '') AS type, s.dn_no, s.dn_dt, coalesce(s.tot_dn_amt, 0) AS tot_amt,
               coalesce(s.tot_base_amt, 0) AS tot_base_amt, coalesce(s.bal_amt, 0) AS bal_amt, s.currency_code
        {Documents}
        ORDER BY s.id
        """;

    // SD-BR-809: every clearing line of the documents. Kind 0 receipt line (amount and discount), 1 Credit Memo applied to the
    // invoice, 2 the Credit Memo's own applied amount (ArClearingKind)
    private const string SelectClearings = $"""
        SELECT x.sales_invoice_id AS document_id, 0 AS kind, coalesce(x.cls_amt, 0) AS amount, coalesce(x.dc_amt, 0) AS dc_amt
        FROM sd_ar_clear x
        WHERE x.company_id = @CompanyId AND x.sales_invoice_id IN (SELECT s.id {Documents})
        UNION ALL
        SELECT a.sales_invoice_id, 1, coalesce(cc.cls_amt, 0), 0
        FROM sd_cm_clear cc
        JOIN sd_cm_apply a ON a.id = cc.cm_apply_id AND a.company_id = cc.company_id
        WHERE cc.company_id = @CompanyId AND a.sales_invoice_id IN (SELECT s.id {Documents})
        UNION ALL
        SELECT cc.credit_memo_id, 2, coalesce(cc.cls_amt, 0), 0
        FROM sd_cm_clear cc
        WHERE cc.company_id = @CompanyId AND cc.credit_memo_id IN (SELECT s.id {Documents})
        """;

    private const string SelectCustomerName = "SELECT c_name FROM bc_customer WHERE id = @CustomerId AND company_id = @CompanyId";

    public Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            SelectCustomerName, new { CustomerId = customerId, CompanyId = companyId }, transaction, cancellationToken: cancellationToken));

    public async Task<IReadOnlyList<OpenBalanceInvoice>> FindDocumentsAsync(
        OpenBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<OpenBalanceInvoice>(
            new CommandDefinition(SelectDocuments, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<OpenBalanceClearing>> FindClearingsAsync(
        OpenBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. (await transaction.Connection!.QueryAsync<(long DocumentId, int Kind, decimal Amount, decimal DcAmt)>(
            new CommandDefinition(SelectClearings, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken)))
            .Select(r => new OpenBalanceClearing(r.DocumentId, (ArClearingKind)r.Kind, r.Amount, r.DcAmt))];

    private static object Parameters(OpenBalanceFilter filter, long companyId) =>
        new { CompanyId = companyId, filter.CustomerId, filter.CurrencyCode };
}
