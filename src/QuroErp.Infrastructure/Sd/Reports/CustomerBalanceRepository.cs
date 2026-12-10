using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the customer balance report (SD-UC-035, SD-UC-036). Every read is the signed-in company's.</summary>
internal sealed class CustomerBalanceRepository : ICustomerBalanceRepository
{
    // SD-BR-801, SD-BR-805: the invoices and Credit Memos dated on or before the as-of date, not void; the customer name matches from
    // its start in any case
    private const string Documents = """
        FROM sd_sales_invoice s
        JOIN bc_customer c ON c.id = s.customer_id AND c.company_id = s.company_id
        WHERE s.company_id = @CompanyId
          AND coalesce(s.status, '') <> 'VO'
          AND s.dn_dt <= @AsOf
          AND (@CName::varchar IS NULL OR starts_with(upper(c.c_name), @CName))
          AND (@CurrencyCode::varchar IS NULL OR s.currency_code = @CurrencyCode)
          AND (@CustomerIds::bigint[] IS NULL OR s.customer_id = ANY(@CustomerIds))
        """;

    private const string SelectDocuments = $"""
        SELECT s.id, s.customer_id, c.c_name AS customer_name, coalesce(s.type, '') AS type, s.dn_no, s.dn_dt, s.due_dt,
               coalesce(s.tot_dn_amt, 0) AS tot_amt, coalesce(s.tot_base_amt, 0) AS tot_base_amt, s.currency_code
        {Documents}
        ORDER BY s.id
        """;

    // SD-BR-801, SD-BR-257: each clearing line by its own date. Kind 0 receipt line (amount and discount), 1 Credit Memo applied to
    // the invoice, 2 the Credit Memo's own applied amount (ArClearingKind)
    private const string SelectClearings = $"""
        SELECT x.sales_invoice_id AS document_id, 0 AS kind, x.cls_dt, coalesce(x.cls_amt, 0) AS cls_amt, coalesce(x.dc_amt, 0) AS dc_amt
        FROM sd_ar_clear x
        WHERE x.company_id = @CompanyId AND x.cls_dt <= @AsOf AND x.sales_invoice_id IN (SELECT s.id {Documents})
        UNION ALL
        SELECT a.sales_invoice_id, 1, cc.cls_dt, coalesce(cc.cls_amt, 0), 0
        FROM sd_cm_clear cc
        JOIN sd_cm_apply a ON a.id = cc.cm_apply_id AND a.company_id = cc.company_id
        WHERE cc.company_id = @CompanyId AND cc.cls_dt <= @AsOf AND a.sales_invoice_id IN (SELECT s.id {Documents})
        UNION ALL
        SELECT cc.credit_memo_id, 2, cc.cls_dt, coalesce(cc.cls_amt, 0), 0
        FROM sd_cm_clear cc
        WHERE cc.company_id = @CompanyId AND cc.cls_dt <= @AsOf AND cc.credit_memo_id IN (SELECT s.id {Documents})
        """;

    private const string SelectCustomerNames =
        "SELECT c_name FROM bc_customer WHERE company_id = @CompanyId AND id = ANY(@CustomerIds) ORDER BY c_name, id";

    public async Task<IReadOnlyList<ArAgingDocument>> FindDocumentsAsync(
        CustomerBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ArAgingDocument>(
            new CommandDefinition(SelectDocuments, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<CustomerBalanceClearing>> FindClearingsAsync(
        CustomerBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. (await transaction.Connection!.QueryAsync<(long DocumentId, int Kind, DateOnly ClsDt, decimal ClsAmt, decimal DcAmt)>(
            new CommandDefinition(SelectClearings, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken)))
            .Select(r => new CustomerBalanceClearing(r.DocumentId, (ArClearingKind)r.Kind, r.ClsDt, r.ClsAmt, r.DcAmt))];

    public async Task<IReadOnlyList<string>> FindCustomerNamesAsync(
        IReadOnlyList<long> customerIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<string>(new CommandDefinition(
            SelectCustomerNames, new { CompanyId = companyId, CustomerIds = customerIds.ToArray() }, transaction,
            cancellationToken: cancellationToken))];

    private static object Parameters(CustomerBalanceFilter filter, long companyId) =>
        new { CompanyId = companyId, filter.AsOf, filter.CName, filter.CurrencyCode, CustomerIds = filter.CustomerIds?.ToArray() };
}
