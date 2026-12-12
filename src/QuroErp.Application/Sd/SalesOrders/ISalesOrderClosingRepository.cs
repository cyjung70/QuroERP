using System.Data;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Application.Sd.SalesOrders;

/// <summary>An order line of a closed order: ordered and shipped qty (SD-BR-014). An order without lines has one row of zeros.</summary>
public sealed record ClosedOrderLine(long SalesOrderId, decimal SoQty, decimal ShipQty);

/// <summary>Sales order closings (sd_sales_order_closing) and the order statuses they set. Every call is the given company's.</summary>
public interface ISalesOrderClosingRepository
{
    /// <summary>Locks the company's closings until the transaction ends, so two closings or cancels run one after the other.</summary>
    Task LockAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Every closing, latest close date first.</summary>
    Task<IReadOnlyList<SalesOrderClosingPeriod>> ListAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new closing id.</returns>
    Task<long> InsertAsync(DateOnly? fromDt, DateOnly closeDt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<bool> DeleteAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>SD-BR-013: sets every order dated in the period (from null: no start) that is not CL to CL.</summary>
    /// <returns>The number of orders set to CL.</returns>
    Task<int> CloseOrdersAsync(DateOnly? fromDt, DateOnly closeDt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The lines of the CL orders dated in the period (from null: no start), with their shipped qty.</summary>
    Task<IReadOnlyList<ClosedOrderLine>> FindClosedOrderLinesAsync(
        DateOnly? fromDt, DateOnly closeDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Sets the status of each order.</summary>
    Task SetStatusesAsync(
        IReadOnlyList<(long SalesOrderId, string Status)> statuses, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
