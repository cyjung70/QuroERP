using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the customer payment list (SD-UC-037). Every read is the signed-in company's.</summary>
internal sealed class CustomerPaymentRepository : ICustomerPaymentRepository
{
    // SD-BR-806: the receipts dated in the period (both ends included), of a customer whose name starts with the condition
    private const string SelectPayments = """
        SELECT r.id, r.customer_id, coalesce(c.c_name, '') AS customer_name, r.cls_ar_no, r.cls_dt, r.pay_method, r.ref_no, r.remarks,
               r.currency_code, r.total_amt
        FROM sd_ar_receipt r
        LEFT JOIN bc_customer c ON c.id = r.customer_id AND c.company_id = r.company_id
        WHERE r.company_id = @CompanyId
          AND r.cls_dt BETWEEN @From AND @To
          AND (@CNamePrefix::varchar IS NULL OR starts_with(upper(c.c_name), @CNamePrefix))
        ORDER BY r.id
        """;

    public async Task<IReadOnlyList<CustomerPayment>> FindPaymentsAsync(
        CustomerPaymentFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<CustomerPayment>(new CommandDefinition(
            SelectPayments, new { CompanyId = companyId, filter.From, filter.To, filter.CNamePrefix }, transaction,
            cancellationToken: cancellationToken))];
}
