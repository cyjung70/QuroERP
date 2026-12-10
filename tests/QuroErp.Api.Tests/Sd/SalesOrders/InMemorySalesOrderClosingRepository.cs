using System.Data;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Api.Tests.Sd.SalesOrders;

/// <summary>
/// Sales order closings and the orders they close, in memory. The SQL is covered by SalesOrderClosingRepositoryTests on real
/// PostgreSQL. No closing and no order at start; tests add orders with <see cref="AddOrder"/>.
/// </summary>
public sealed class InMemorySalesOrderClosingRepository : ISalesOrderClosingRepository
{
    private static readonly DateTimeOffset At = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly Lock _gate = new();
    private readonly List<SalesOrderClosingPeriod> _closings = [];
    private readonly List<Order> _orders = [];

    /// <summary>An order with its order date, status and (so qty, ship qty) lines.</summary>
    public sealed record Order(long Id, long CompanyId, DateOnly SoDt, string Status, IReadOnlyList<(decimal SoQty, decimal ShipQty)> Lines);

    public void AddOrder(long id, DateOnly soDt, string status, params (decimal SoQty, decimal ShipQty)[] lines) =>
        AddOrder(id, ApiFactory.CompanyId, soDt, status, lines);

    public void AddOrder(long id, long companyId, DateOnly soDt, string status, params (decimal SoQty, decimal ShipQty)[] lines)
    {
        lock (_gate)
        {
            _orders.Add(new Order(id, companyId, soDt, status, lines));
        }
    }

    public string StatusOf(long id)
    {
        lock (_gate)
        {
            return _orders.Single(o => o.Id == id).Status;
        }
    }

    public int ClosingCount
    {
        get
        {
            lock (_gate)
            {
                return _closings.Count;
            }
        }
    }

    public Task LockAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IReadOnlyList<SalesOrderClosingPeriod>> ListAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<SalesOrderClosingPeriod>>([.. _closings.OrderByDescending(c => c.CloseDt)]);
        }
    }

    public Task<long> InsertAsync(
        DateOnly? fromDt, DateOnly closeDt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var id = _closings.Count == 0 ? 1 : _closings.Max(c => c.Id) + 1;
            _closings.Add(new SalesOrderClosingPeriod(id, fromDt, closeDt, At, user));
            return Task.FromResult(id);
        }
    }

    public Task<bool> DeleteAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_closings.RemoveAll(c => c.Id == id) == 1);
        }
    }

    public Task<int> CloseOrdersAsync(
        DateOnly? fromDt, DateOnly closeDt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var count = 0;
            for (var i = 0; i < _orders.Count; i++)
            {
                if (InPeriod(_orders[i], fromDt, closeDt, companyId) && _orders[i].Status != SalesOrderStatus.Closed)
                {
                    _orders[i] = _orders[i] with { Status = SalesOrderStatus.Closed };
                    count++;
                }
            }
            return Task.FromResult(count);
        }
    }

    public Task<IReadOnlyList<ClosedOrderLine>> FindClosedOrderLinesAsync(
        DateOnly? fromDt, DateOnly closeDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<ClosedOrderLine>>(
            [
                .. _orders.Where(o => InPeriod(o, fromDt, closeDt, companyId) && o.Status == SalesOrderStatus.Closed)
                    .SelectMany(o => o.Lines.Count == 0
                        ? [new ClosedOrderLine(o.Id, 0m, 0m)]
                        : o.Lines.Select(l => new ClosedOrderLine(o.Id, l.SoQty, l.ShipQty))),
            ]);
        }
    }

    public Task SetStatusesAsync(
        IReadOnlyList<(long SalesOrderId, string Status)> statuses, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            foreach (var (id, status) in statuses)
            {
                var i = _orders.FindIndex(o => o.Id == id && o.CompanyId == companyId);
                _orders[i] = _orders[i] with { Status = status };
            }
            return Task.CompletedTask;
        }
    }

    private static bool InPeriod(Order order, DateOnly? fromDt, DateOnly closeDt, long companyId) =>
        order.CompanyId == companyId && (fromDt is null || order.SoDt >= fromDt) && order.SoDt <= closeDt;
}
