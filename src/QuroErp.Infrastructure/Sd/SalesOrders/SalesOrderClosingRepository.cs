using System.Data;
using Dapper;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Infrastructure.Sd.SalesOrders;

/// <summary>
/// Sales order closings (SD-UC-005). Every statement is the given company's. An order is dated by its order date, or by its
/// creation when a migrated order has none (as in the open sales order report).
/// </summary>
internal sealed class SalesOrderClosingRepository : ISalesOrderClosingRepository
{
    private const string Lock = "SELECT pg_advisory_xact_lock(hashtext('sd_sales_order_closing:' || @CompanyId))";

    private const string SelectAll = """
        SELECT id, from_dt, close_dt, created_at, created_by
        FROM sd_sales_order_closing
        WHERE company_id = @CompanyId
        ORDER BY close_dt DESC, id DESC
        """;

    private const string Insert = """
        INSERT INTO sd_sales_order_closing (company_id, from_dt, close_dt, created_by, updated_by)
        VALUES (@CompanyId, @FromDt, @CloseDt, @User, @User)
        RETURNING id
        """;

    private const string Delete = "DELETE FROM sd_sales_order_closing WHERE company_id = @CompanyId AND id = @Id";

    // A draft order (BC-BR-602) is not closed or reopened: it is not counted until it is confirmed
    private const string InPeriod = """
        o.company_id = @CompanyId AND o.confirm_status = 'CF'
          AND (@FromDt::date IS NULL OR coalesce(o.so_dt, o.created_at::date) >= @FromDt)
          AND coalesce(o.so_dt, o.created_at::date) <= @CloseDt
        """;

    // SD-BR-013
    private const string CloseOrders = $"""
        UPDATE sd_sales_order o
        SET status = 'CL', updated_at = now(), updated_by = @User
        WHERE {InPeriod}
          AND o.status IS DISTINCT FROM 'CL'
        """;

    // SD-BR-014: an order without lines gives one row of zeros
    private const string SelectClosedLines = $"""
        SELECT o.id AS sales_order_id, coalesce(l.so_qty, 0) AS so_qty, coalesce(l.ship_qty, 0) AS ship_qty
        FROM sd_sales_order o
        LEFT JOIN sd_sales_order_line l ON l.sales_order_id = o.id AND l.company_id = o.company_id
        WHERE {InPeriod}
          AND o.status = 'CL'
        ORDER BY o.id, l.id
        """;

    private const string SetStatuses = """
        UPDATE sd_sales_order o
        SET status = v.status, updated_at = now(), updated_by = @User
        FROM unnest(@Ids, @Statuses) AS v (id, status)
        WHERE o.company_id = @CompanyId AND o.id = v.id
        """;

    public Task LockAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(Lock, new { CompanyId = companyId }, transaction, cancellationToken: cancellationToken));

    public async Task<IReadOnlyList<SalesOrderClosingPeriod>> ListAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. (await transaction.Connection!.QueryAsync<StoredClosing>(
            new CommandDefinition(SelectAll, new { CompanyId = companyId }, transaction, cancellationToken: cancellationToken))).Select(r => r.ToPeriod())];

    public Task<long> InsertAsync(
        DateOnly? fromDt, DateOnly closeDt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleAsync<long>(new CommandDefinition(
            Insert, new { CompanyId = companyId, FromDt = fromDt, CloseDt = closeDt, User = user }, transaction, cancellationToken: cancellationToken));

    public async Task<bool> DeleteAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            Delete, new { CompanyId = companyId, Id = id }, transaction, cancellationToken: cancellationToken)) == 1;

    public Task<int> CloseOrdersAsync(
        DateOnly? fromDt, DateOnly closeDt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            CloseOrders, new { CompanyId = companyId, FromDt = fromDt, CloseDt = closeDt, User = user }, transaction, cancellationToken: cancellationToken));

    public async Task<IReadOnlyList<ClosedOrderLine>> FindClosedOrderLinesAsync(
        DateOnly? fromDt, DateOnly closeDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ClosedOrderLine>(new CommandDefinition(
            SelectClosedLines, new { CompanyId = companyId, FromDt = fromDt, CloseDt = closeDt }, transaction, cancellationToken: cancellationToken))];

    public async Task SetStatusesAsync(
        IReadOnlyList<(long SalesOrderId, string Status)> statuses, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        if (statuses.Count == 0)
        {
            return;
        }
        await transaction.Connection!.ExecuteAsync(new CommandDefinition(
            SetStatuses,
            new
            {
                CompanyId = companyId,
                Ids = statuses.Select(s => s.SalesOrderId).ToArray(),
                Statuses = statuses.Select(s => s.Status).ToArray(),
                User = user,
            },
            transaction, cancellationToken: cancellationToken));
    }

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record StoredClosing(long Id, DateOnly? FromDt, DateOnly CloseDt, DateTime CreatedAt, string CreatedBy)
    {
        public SalesOrderClosingPeriod ToPeriod() =>
            new(Id, FromDt, CloseDt, new DateTimeOffset(DateTime.SpecifyKind(CreatedAt, DateTimeKind.Utc)), CreatedBy);
    }
}
