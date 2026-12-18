using System.Data;
using Dapper;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Common.Posting;

/// <summary>
/// What the posting event publisher reads to finish the payload lines (posting-events.md 5.1): the base currency and its decimals,
/// the service items, and the headers of goods receipt, sales order and shipment lines.
/// </summary>
internal sealed class PostingReferenceRepository : IPostingReferenceRepository
{
    // Without a company row the base currency is USD, as on the documents
    private const string DefaultBaseCurrency = "USD";
    private const int DefaultDecimals = 2;

    private const string BaseCurrency = """
        SELECT c.base_currency_code AS code, cur.decimals
        FROM bc_company c
        LEFT JOIN bc_currency cur ON cur.currency_code = c.base_currency_code
        WHERE c.id = @CompanyId
        """;

    private const string ServiceItems = """
        SELECT id FROM bc_item WHERE company_id = @CompanyId AND id = ANY(@Ids) AND type = 'SERVICE'
        """;

    private static readonly Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["GR"] = """
            SELECT l.id AS line_id, h.id AS doc_id, h.gr_no AS doc_no
            FROM mm_goods_receipt_line l JOIN mm_goods_receipt h ON h.id = l.goods_receipt_id
            WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids)
            """,
        ["SO"] = """
            SELECT l.id AS line_id, h.id AS doc_id, h.so_no AS doc_no
            FROM sd_sales_order_line l JOIN sd_sales_order h ON h.id = l.sales_order_id
            WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids)
            """,
        ["SH"] = """
            SELECT l.id AS line_id, h.id AS doc_id, h.ship_no AS doc_no
            FROM sd_shipment_line l JOIN sd_shipment h ON h.id = l.shipment_id
            WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids)
            """,
    };

    public async Task<PostingReferences> ReadAsync(
        PostingReferenceQuery query, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var connection = transaction.Connection!;
        var currency = await connection.QuerySingleOrDefaultAsync<CurrencyRow>(
            CompanySql.Command(BaseCurrency, companyId, null, transaction, cancellationToken));

        var services = query.ItemIds.Count == 0
            ? []
            : (await connection.QueryAsync<long>(CompanySql.Command(
                ServiceItems, companyId, new { Ids = query.ItemIds.ToArray() }, transaction, cancellationToken))).ToHashSet();

        var headers = new Dictionary<PostingSourceLine, PostingSourceHeader>();
        foreach (var group in query.SourceLines.GroupBy(l => l.DocType))
        {
            if (!Headers.TryGetValue(group.Key, out var sql))
            {
                continue;
            }
            var rows = await connection.QueryAsync<HeaderRow>(CompanySql.Command(
                sql, companyId, new { Ids = group.Select(l => l.LineId).Distinct().ToArray() }, transaction, cancellationToken));
            foreach (var row in rows)
            {
                headers[new(group.Key, row.LineId)] = new(row.DocId, row.DocNo);
            }
        }

        return new PostingReferences(
            currency?.Code ?? DefaultBaseCurrency, currency?.Decimals ?? DefaultDecimals, services, headers);
    }

    private sealed record CurrencyRow(string Code, int? Decimals);

    private sealed record HeaderRow(long LineId, long DocId, string DocNo);
}
