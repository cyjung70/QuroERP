using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Application.Sd.SalesOrders;

/// <summary>
/// Sales order closing (SD-UC-005): the closing list, closing a period (SD-BR-013) and cancelling the last closing (SD-BR-014).
/// Closing and cancelling lock the company's closings first, so a second request waits and then checks against the first.
/// </summary>
public sealed class SalesOrderClosingService(
    ISalesOrderClosingRepository closings,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public const string RequiredCode = "Common-E-005";
    public const string NotFoundCode = "Common-E-006";

    /// <summary>Every closing, latest close date first.</summary>
    public async Task<IReadOnlyList<SalesOrderClosingDto>> ListAsync(CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await closings.ListAsync(companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new SalesOrderClosingDto(r.Id, r.FromDt, r.CloseDt, r.CreatedAt, r.CreatedBy))];
    }

    /// <summary>SD-BR-013: sets every order dated in the period to CL and records the closing.</summary>
    /// <exception cref="DomainException">Common-E-005 without closeDt; SD-E-013 for a period that does not follow the last closing.</exception>
    public async Task<CloseSalesOrdersResult> CloseAsync(CloseSalesOrdersRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var closeDt = request.CloseDt ?? throw new DomainException(RequiredCode, "closeDt");
        var companyId = companyContext.CompanyId;

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        await closings.LockAsync(companyId, tx, cancellationToken);
        var all = await closings.ListAsync(companyId, tx, cancellationToken);
        SalesOrderClosing.EnsurePeriod(request.FromDt, closeDt, SalesOrderClosing.Last(all));
        var closed = await closings.CloseOrdersAsync(request.FromDt, closeDt, user, companyId, tx, cancellationToken);
        var id = await closings.InsertAsync(request.FromDt, closeDt, user, companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new CloseSalesOrdersResult(id, closed);
    }

    /// <summary>SD-BR-014: reopens the orders of the last closing by their shipped qty and removes the closing.</summary>
    /// <exception cref="DomainException">Common-E-005 without closingId.</exception>
    /// <exception cref="NotFoundException">Common-E-006 for an unknown closing.</exception>
    /// <exception cref="ConflictException">409 SD-E-014 when it is not the last closing.</exception>
    public async Task<CancelSalesOrderClosingResult> CancelAsync(CancelSalesOrderClosingRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var closingId = request.ClosingId ?? throw new DomainException(RequiredCode, "closingId");
        var companyId = companyContext.CompanyId;

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        await closings.LockAsync(companyId, tx, cancellationToken);
        var all = await closings.ListAsync(companyId, tx, cancellationToken);
        var closing = all.FirstOrDefault(c => c.Id == closingId) ?? throw new NotFoundException(NotFoundCode, closingId);
        if (SalesOrderClosing.NotLastArgs(closingId, all) is { } args)
        {
            throw new ConflictException(SalesOrderClosing.NotLastCode, args);
        }

        var lines = await closings.FindClosedOrderLinesAsync(
            SalesOrderClosing.ReopenFrom(closing, all), closing.CloseDt, companyId, tx, cancellationToken);
        var reopened = lines.GroupBy(l => l.SalesOrderId)
            .Select(g => (SalesOrderId: g.Key, Status: SalesOrderClosing.ReopenedStatus(g.Select(l => (l.SoQty, l.ShipQty)))))
            .Where(o => o.Status != SalesOrderStatus.Closed)
            .ToList();
        await closings.SetStatusesAsync(reopened, user, companyId, tx, cancellationToken);
        await closings.DeleteAsync(closingId, companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new CancelSalesOrderClosingResult(reopened.Count);
    }
}
