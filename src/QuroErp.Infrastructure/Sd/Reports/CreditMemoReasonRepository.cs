using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the Credit Memo reason report (SD-UC-010). Every read is the signed-in company's.</summary>
internal sealed class CreditMemoReasonRepository : ICreditMemoReasonRepository
{
    // SD-BR-964: the Credit Memos (type CM, SD-BR-120), not void, by Credit Memo date (a migrated one without a date counts from its
    // creation, as on the Credit Memo screen)
    private const string SelectMemos = """
        SELECT d.id, d.customer_id, c.c_name AS customer_name, coalesce(d.cm_reason01, false) AS r1, coalesce(d.cm_reason02, false) AS r2,
               coalesce(d.cm_reason03, false) AS r3, coalesce(d.cm_reason04, false) AS r4, coalesce(d.cm_reason05, false) AS r5,
               coalesce(d.cm_reason06, false) AS r6, coalesce(d.cm_reason07, false) AS r7, coalesce(d.cm_reason08, false) AS r8,
               d.supply_amt, coalesce(d.tot_dn_amt, 0) AS tot_dn_amt, d.currency_code, d.exchange_rate
        FROM sd_sales_invoice d
        JOIN bc_customer c ON c.id = d.customer_id AND c.company_id = d.company_id
        WHERE d.company_id = @CompanyId
          AND d.type = 'CM'
          AND coalesce(d.status, '') <> 'VO'
          AND coalesce(d.dn_dt, d.created_at::date) BETWEEN @From AND @To
          AND (@CNamePrefix::varchar IS NULL OR starts_with(upper(c.c_name), @CNamePrefix))
        ORDER BY d.id
        """;

    public async Task<IReadOnlyList<CreditMemoReasonMemo>> FindMemosAsync(
        CreditMemoReasonFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<CreditMemoReasonMemo>(new CommandDefinition(
            SelectMemos, new { CompanyId = companyId, filter.CNamePrefix, filter.From, filter.To }, transaction,
            cancellationToken: cancellationToken))];
}
