using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the customer transaction report (SD-UC-040). Every read is the signed-in company's.</summary>
internal sealed class CustomerTransactionRepository : ICustomerTransactionRepository
{
    private const string SelectCustomerName = "SELECT c_name FROM bc_customer WHERE id = @CustomerId AND company_id = @CompanyId";

    // SD-BR-808: the customer's documents dated in the period. Sales orders with their total; invoices (void ones too, the rules
    // show them as 0) and Credit Memos with their total and current balance; receipts with their applied total (SD-BR-707), their
    // discount and the Credit Memos applied from the receipt screen (apply_flag C, SD-BR-260) to the invoices of their lines
    private const string SelectDocuments = """
        SELECT 'SO' AS trans_type, o.id AS document_id, o.so_no AS trans_no, o.so_dt AS trans_dt, o.currency_code,
               coalesce(o.tot_so_amt, 0) AS so_amt, NULL::numeric AS invoice_amt, NULL::numeric AS payment_amt,
               NULL::numeric AS bal_amt, NULL::numeric AS apply_credit_amt, NULL::numeric AS dc_amt, false AS is_void
        FROM sd_sales_order o
        WHERE o.company_id = @CompanyId AND o.customer_id = @CustomerId AND o.so_dt BETWEEN @From AND @To AND o.confirm_status = 'CF'
        UNION ALL
        SELECT CASE WHEN s.type = 'CM' THEN 'CM' ELSE 'IV' END, s.id, s.dn_no, s.dn_dt, s.currency_code,
               NULL::numeric, coalesce(s.tot_dn_amt, 0), NULL::numeric, coalesce(s.bal_amt, 0), NULL::numeric, NULL::numeric,
               coalesce(s.status, '') = 'VO'
        FROM sd_sales_invoice s
        WHERE s.company_id = @CompanyId AND s.customer_id = @CustomerId AND s.dn_dt BETWEEN @From AND @To
          AND s.type IN ('IV', 'CM')
        UNION ALL
        SELECT 'CR', r.id, r.cls_ar_no, r.cls_dt, r.currency_code,
               NULL::numeric, NULL::numeric, r.total_amt, NULL::numeric,
               coalesce((SELECT sum(cc.cls_amt)
                         FROM sd_cm_apply a
                         JOIN sd_cm_clear cc ON cc.cm_apply_id = a.id AND cc.company_id = a.company_id
                         WHERE a.company_id = r.company_id AND a.apply_flag = 'C'
                           AND a.sales_invoice_id IN (SELECT x.sales_invoice_id FROM sd_ar_clear x
                                                      WHERE x.ar_receipt_id = r.id AND x.company_id = r.company_id)), 0),
               r.dc_amt, false
        FROM sd_ar_receipt r
        WHERE r.company_id = @CompanyId AND r.customer_id = @CustomerId AND r.cls_dt BETWEEN @From AND @To
        """;

    public Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            SelectCustomerName, new { CustomerId = customerId, CompanyId = companyId }, transaction, cancellationToken: cancellationToken));

    public async Task<IReadOnlyList<CustomerTransaction>> FindAsync(
        CustomerTransactionFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<CustomerTransaction>(new CommandDefinition(
            SelectDocuments, new { CompanyId = companyId, filter.CustomerId, filter.From, filter.To }, transaction,
            cancellationToken: cancellationToken))];
}
