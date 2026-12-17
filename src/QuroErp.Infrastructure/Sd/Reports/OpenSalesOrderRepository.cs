using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the open sales order report (SD-UC-006, SD-UC-007). Every read is the signed-in company's.</summary>
internal sealed class OpenSalesOrderRepository : IOpenSalesOrderRepository
{
    // SD-BR-960: the orders that are not closed, by order date (a migrated order without one counts from its creation)
    private const string OpenLines = """
        FROM sd_sales_order o
        JOIN sd_sales_order_line l ON l.sales_order_id = o.id AND l.company_id = o.company_id
        JOIN bc_customer c ON c.id = o.customer_id AND c.company_id = o.company_id
        LEFT JOIN bc_item i ON i.id = l.item_id AND i.company_id = o.company_id
        WHERE o.company_id = @CompanyId
          AND o.confirm_status = 'CF'
          AND coalesce(o.status, '') <> 'CL'
          AND coalesce(o.so_dt, o.created_at::date) BETWEEN @From AND @To
          AND (@CNamePrefix::varchar IS NULL OR starts_with(upper(c.c_name), @CNamePrefix))
          AND (@CustomerId::bigint IS NULL OR o.customer_id = @CustomerId)
        """;

    private const string SelectLines = $"""
        SELECT l.id AS sales_order_line_id, o.customer_id, c.c_name AS customer_name, o.so_no,
               coalesce(o.so_dt, o.created_at::date) AS so_dt, o.due_dt, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name,
               coalesce(l.so_qty, 0) AS so_qty, coalesce(l.so_prc, 0) AS so_prc, coalesce(l.dc_rate, 0) AS dc_rate,
               coalesce(l.so_amt, 0) AS so_amt, l.supply_amt, o.currency_code, o.exchange_rate
        {OpenLines}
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
          AND coalesce(sl.sales_order_line_id, il.sales_order_line_id) IN (SELECT l.id {OpenLines})
        ORDER BY sl.id
        """;

    private const string SelectCustomerName = "SELECT c_name FROM bc_customer WHERE id = @CustomerId AND company_id = @CompanyId";

    public async Task<IReadOnlyList<OpenOrderLine>> FindLinesAsync(
        OpenOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<OpenOrderLine>(
            new CommandDefinition(SelectLines, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<OpenOrderShipment>> FindShipmentsAsync(
        OpenOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<OpenOrderShipment>(
            new CommandDefinition(SelectShipments, Parameters(filter, companyId), transaction, cancellationToken: cancellationToken))];

    public Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            SelectCustomerName, new { CustomerId = customerId, CompanyId = companyId }, transaction, cancellationToken: cancellationToken));

    private static object Parameters(OpenOrderFilter filter, long companyId) =>
        new { CompanyId = companyId, filter.CNamePrefix, filter.CustomerId, filter.From, filter.To };
}
