using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the lost sales order report (SD-UC-008, SD-UC-009). Every read is the signed-in company's.</summary>
internal sealed class LostSalesOrderRepository : ILostSalesOrderRepository
{
    // SD-BR-962: the closed orders by order date (a migrated order without one counts from its creation), of the items of the
    // conditions. A line without an item has no type, class or use flag, so an item condition leaves it out.
    private const string ClosedLines = """
        FROM sd_sales_order o
        JOIN sd_sales_order_line l ON l.sales_order_id = o.id AND l.company_id = o.company_id
        JOIN bc_customer c ON c.id = o.customer_id AND c.company_id = o.company_id
        LEFT JOIN bc_item i ON i.id = l.item_id AND i.company_id = o.company_id
        WHERE o.company_id = @CompanyId
          AND o.confirm_status = 'CF'
          AND o.status = 'CL'
          AND coalesce(o.so_dt, o.created_at::date) BETWEEN @From AND @To
          AND (@ItemType::varchar IS NULL OR i.type = @ItemType)
          AND (@ItemClass::varchar IS NULL OR i.class = @ItemClass)
          AND (@Valid::varchar IS NULL OR coalesce(i.valid_flag, 'Y') = @Valid)
          AND (@ItemCdPrefix::varchar IS NULL OR starts_with(i.item_cd, @ItemCdPrefix))
        """;

    // SD-BR-963: the item's current stock over every warehouse, location and lot
    private const string SelectLines = $"""
        SELECT l.id AS sales_order_line_id, i.class AS item_class, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name, o.so_no,
               c.c_name AS customer_name, coalesce(o.so_dt, o.created_at::date) AS so_dt, o.due_dt,
               coalesce((SELECT sum(h.onhand_qty) FROM mm_onhand h WHERE h.company_id = o.company_id AND h.item_id = l.item_id), 0)
                   AS onhand_qty,
               coalesce(l.so_qty, 0) AS so_qty, coalesce(l.so_prc, 0) AS so_prc, coalesce(l.dc_rate, 0) AS dc_rate,
               coalesce(l.so_amt, 0) AS so_amt, coalesce(l.supply_amt, 0) AS supply_amt, o.currency_code, o.exchange_rate
        {ClosedLines}
        ORDER BY l.id
        """;

    // A shipment line ships an order line directly, or the bill-first invoice line of one (SD-BR-176); void shipments do not count
    private const string SelectShipments = $"""
        SELECT coalesce(sl.sales_order_line_id, il.sales_order_line_id) AS sales_order_line_id, sl.ship_qty, sl.ship_prc,
               coalesce(sl.dc_rate, 0) AS dc_rate
        FROM sd_shipment_line sl
        JOIN sd_shipment s ON s.id = sl.shipment_id AND s.company_id = sl.company_id AND s.status <> 'VO' AND s.confirm_status = 'CF'
        LEFT JOIN sd_sales_invoice_line il ON il.id = sl.sales_invoice_line_id AND il.company_id = sl.company_id
        WHERE sl.company_id = @CompanyId
          AND coalesce(sl.sales_order_line_id, il.sales_order_line_id) IN (SELECT l.id {ClosedLines})
        ORDER BY sl.id
        """;

    public async Task<IReadOnlyList<LostOrderLine>> FindLinesAsync(
        LostOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<LostOrderLine>(
            new CommandDefinition(SelectLines, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<OpenOrderShipment>> FindShipmentsAsync(
        LostOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<OpenOrderShipment>(
            new CommandDefinition(SelectShipments, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken))];

    private static object Parameters(LostOrderFilter filter, long companyId) =>
        new { CompanyId = companyId, filter.From, filter.To, filter.ItemType, filter.ItemClass, filter.Valid, filter.ItemCdPrefix };
}
