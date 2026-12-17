using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the daily report (SD-UC-042). Every read is the signed-in company's.</summary>
internal sealed class DailyReportRepository : IDailyReportRepository
{
    // SD-BR-810: the documents dated on the day. Invoices and Credit Memos with their total (not void), goods receipts of items with
    // their total (a void one has total 0, MM-BR-105), payments with what was paid (pay_amt, MM-BR-958) and receipts with their total
    private const string SelectDocuments = """
        SELECT s.type AS trans_type, s.id AS document_id, s.dn_no AS trans_no, coalesce(s.customer_id, 0) AS partner_id,
               coalesce(c.c_name, '') AS partner_name, s.currency_code, coalesce(s.tot_dn_amt, 0) AS amount
        FROM sd_sales_invoice s
        LEFT JOIN bc_customer c ON c.id = s.customer_id AND c.company_id = s.company_id
        WHERE s.company_id = @CompanyId AND s.dn_dt = @Day AND s.type IN ('IV', 'CM') AND coalesce(s.status, '') <> 'VO'
        UNION ALL
        SELECT 'GR', g.id, g.gr_no, coalesce(g.vendor_id, 0), coalesce(v.v_name, ''), g.currency_code, coalesce(g.tot_gr_amt, 0)
        FROM mm_goods_receipt g
        LEFT JOIN bc_vendor v ON v.id = g.vendor_id AND v.company_id = g.company_id
        WHERE g.company_id = @CompanyId AND g.gr_dt = @Day AND coalesce(g.type, 'ITEM') = 'ITEM' AND coalesce(g.tot_gr_amt, 0) <> 0
          AND g.confirm_status = 'CF'
        UNION ALL
        SELECT 'PY', a.id, a.cls_ap_no, coalesce(a.vendor_id, 0), coalesce(v.v_name, ''), a.currency_code, a.pay_amt
        FROM mm_ap_payment a
        LEFT JOIN bc_vendor v ON v.id = a.vendor_id AND v.company_id = a.company_id
        WHERE a.company_id = @CompanyId AND a.cls_dt = @Day
        UNION ALL
        SELECT 'CR', r.id, r.cls_ar_no, coalesce(r.customer_id, 0), coalesce(c.c_name, ''), r.currency_code, coalesce(r.total_amt, 0)
        FROM sd_ar_receipt r
        LEFT JOIN bc_customer c ON c.id = r.customer_id AND c.company_id = r.company_id
        WHERE r.company_id = @CompanyId AND r.cls_dt = @Day
        """;

    public async Task<IReadOnlyList<DailyTransaction>> FindAsync(
        DateOnly day, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<DailyTransaction>(new CommandDefinition(
            SelectDocuments, new { CompanyId = companyId, Day = day }, transaction, cancellationToken: cancellationToken))];
}
