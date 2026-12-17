using System.Data;
using Dapper;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.GoodsReceipts;

namespace QuroErp.Infrastructure.Mm.Reports;

/// <summary>Reads of the back order list (MM-UC-007). Every read is the signed-in company's.</summary>
internal sealed class BackOrderListRepository : IBackOrderListRepository
{
    private const string SelectReceiptLines = """
        SELECT gl.item_id, i.item_cd, coalesce(gl.item_name, i.item_name) AS item_name, i.type AS item_type,
               coalesce(gl.gr_qty, 0) AS gr_qty
        FROM mm_goods_receipt g
        JOIN mm_goods_receipt_line gl ON gl.goods_receipt_id = g.id AND gl.company_id = g.company_id
        JOIN bc_item i ON i.id = gl.item_id AND i.company_id = g.company_id
        WHERE g.company_id = @CompanyId AND g.confirm_status = 'CF' AND g.gr_no = @GrNo
        ORDER BY gl.seq, gl.id
        """;

    // MM-BR-151: the order lines of the items in orders that are not closed (a migrated order without a date counts from its creation)
    private const string SelectOrderLines = """
        SELECT l.item_id, o.customer_id, c.c_name AS customer_name, o.id AS sales_order_id, o.so_no,
               coalesce(o.so_dt, o.created_at::date) AS so_dt, o.status, coalesce(l.so_qty, 0) AS so_qty, l.ship_qty
        FROM sd_sales_order o
        JOIN sd_sales_order_line l ON l.sales_order_id = o.id AND l.company_id = o.company_id
        JOIN bc_customer c ON c.id = o.customer_id AND c.company_id = o.company_id
        WHERE o.company_id = @CompanyId
          AND o.confirm_status = 'CF'
          AND coalesce(o.status, '') <> 'CL'
          AND l.item_id = ANY(@ItemIds)
        ORDER BY l.id
        """;

    public async Task<IReadOnlyList<BackOrderReceiptLine>> FindReceiptLinesAsync(
        string grNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<BackOrderReceiptLine>(new CommandDefinition(
            SelectReceiptLines, new { CompanyId = companyId, GrNo = grNo }, transaction, cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<BackOrderOrderLine>> FindOrderLinesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<BackOrderOrderLine>(new CommandDefinition(
            SelectOrderLines, new { CompanyId = companyId, ItemIds = itemIds.ToArray() }, transaction, cancellationToken: cancellationToken))];
}
