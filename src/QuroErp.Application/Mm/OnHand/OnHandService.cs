using System.Data;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.OnHand;

namespace QuroErp.Application.Mm.OnHand;

/// <summary>One mm_onhand key with its item, warehouse, Location and Lot (TASK-CORE-142).</summary>
public sealed record OnHandListRow(
    long ItemId, string ItemCd, string? ItemName, string? Unit, long WarehouseId, string WarehouseCode, string WarehouseName,
    long LocationId, string LocationCode, long LotId, string LotNo, DateOnly? ExpiryDt, decimal OnHandQty);

/// <summary>Reads of the on-hand search. Every read is the rows of companyId only (TASK-CORE-091).</summary>
public interface IOnHandRepository
{
    /// <summary>
    /// The mm_onhand keys whose on hand is not zero, of the item and the warehouse when given, in item code, warehouse code, Location
    /// code and Lot number order: the rows <paramref name="offset"/> to <paramref name="offset"/> + <paramref name="limit"/> and the
    /// row count of the conditions.
    /// </summary>
    Task<(IReadOnlyList<OnHandListRow> Rows, int Total)> SearchAsync(
        long? itemId, long? warehouseId, int offset, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// On-hand search by item, warehouse, Location and Lot (TASK-CORE-142, mcp-server.md "stock_on_hand"): the current mm_onhand
/// balances of the signed-in company, without the keys whose on hand is zero. Read only.
/// </summary>
public sealed class OnHandService(IOnHandRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    public async Task<OnHandListDto> SearchAsync(OnHandQuery query, CancellationToken cancellationToken)
    {
        var size = Math.Clamp(query.Size, 1, OnHandRoutes.MaxPageSize);
        var page = Math.Max(query.Page, 1);
        var offset = (int)Math.Min((long)(page - 1) * size, int.MaxValue);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var (rows, total) = await repository.SearchAsync(
            query.ItemId, query.WarehouseId, offset, size, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return new OnHandListDto([.. rows.Select(Dto)], total);
    }

    private static OnHandRowDto Dto(OnHandListRow r) => new(
        r.ItemId, r.ItemCd, r.ItemName, r.Unit, r.WarehouseId, r.WarehouseCode, r.WarehouseName, r.LocationId, r.LocationCode, r.LotId,
        r.LotNo, r.ExpiryDt, r.OnHandQty);
}
