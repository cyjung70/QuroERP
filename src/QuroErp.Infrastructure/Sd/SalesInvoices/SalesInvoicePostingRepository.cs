using System.Data;
using Dapper;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Sd.SalesInvoices;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Sd.SalesInvoices;

/// <summary>A sales invoice or Credit Memo (any type and status) as stored, for its posting event (TASK-CORE-084).</summary>
internal sealed class SalesInvoicePostingRepository : ISalesInvoicePostingRepository
{
    private const string Header = """
        SELECT id, coalesce(type, 'IV') AS type, dn_no, coalesce(dn_dt, created_at::date) AS dn_dt, coalesce(customer_id, 0) AS customer_id, currency_code,
               exchange_rate, supply_amt, tax_amt, tot_dn_amt, tot_base_amt
        FROM sd_sales_invoice
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string Lines = """
        SELECT seq, item_id, dn_qty, dn_prc, coalesce(dn_amt, 0) AS dn_amt, supply_amt, tax_amt, tax_code_id
        FROM sd_sales_invoice_line
        WHERE company_id = @CompanyId AND sales_invoice_id = @Id
        ORDER BY seq
        """;

    public async Task<SalesDocumentForPosting?> FindAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        var header = await connection.QuerySingleOrDefaultAsync<HeaderRow>(
            CompanySql.Command(Header, companyId, new { Id = id }, transaction, cancellationToken));
        if (header is null)
        {
            return null;
        }
        var lines = await connection.QueryAsync<LineRow>(CompanySql.Command(Lines, companyId, new { Id = id }, transaction, cancellationToken));
        return new SalesDocumentForPosting(
            header.Id, header.Type, header.DnNo, header.DnDt, header.CustomerId, header.CurrencyCode, header.ExchangeRate, header.SupplyAmt,
            header.TaxAmt, header.TotDnAmt, header.TotBaseAmt,
            [.. lines.Select(l => new PostingLine(l.Seq, l.ItemId, null, l.DnQty, l.DnPrc, l.DnAmt, l.SupplyAmt, l.TaxAmt, l.TaxCodeId))]);
    }

    private sealed record HeaderRow(
        long Id, string Type, string DnNo, DateOnly DnDt, long CustomerId, string? CurrencyCode, decimal? ExchangeRate, decimal? SupplyAmt,
        decimal? TaxAmt, decimal? TotDnAmt, decimal? TotBaseAmt);

    private sealed record LineRow(
        int Seq, long? ItemId, decimal? DnQty, decimal? DnPrc, decimal DnAmt, decimal? SupplyAmt, decimal? TaxAmt, long? TaxCodeId);
}
