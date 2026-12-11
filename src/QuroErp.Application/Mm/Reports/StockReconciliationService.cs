using System.Data;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Mm.Reports;

/// <summary>Reads of the stock reconciliation (MM-UC-019). Every read is the signed-in company's.</summary>
public interface IStockReconciliationRepository
{
    /// <summary>
    /// The on-hand qty and ledger balance (MM-BR-604) of every item + warehouse that has on-hand rows, a closing row of the last
    /// closed month or movements after it, limited to the warehouse and item when given.
    /// </summary>
    Task<IReadOnlyList<StockReconciliationBalance>> FindBalancesAsync(
        long? warehouseId, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The item's on-hand qty and the sum of its on-hand qty in every warehouse, for every item with either not 0, limited to the
    /// item when given. With a warehouse, only the items with on-hand rows in it; the sum is still of every warehouse, as the item's
    /// on-hand is (MM-BR-605).
    /// </summary>
    Task<IReadOnlyList<StockReconciliationItem>> FindItemsAsync(
        long? warehouseId, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The code of the company's warehouse, or null.</summary>
    Task<string?> FindWarehouseCodeAsync(long warehouseId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The code of the company's item, or null.</summary>
    Task<string?> FindItemCodeAsync(long itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Stock reconciliation (MM-UC-019, MM-BR-605): per item + warehouse the on-hand qty, the ledger balance and the difference, and per
/// item the item's on-hand against the warehouse sum. Read only. The screen and PDF use these rows; the month close runs the same
/// check (MM-BR-408) with <see cref="CloseBlockersAsync"/>.
/// </summary>
public sealed class StockReconciliationService(
    IStockReconciliationRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    public async Task<IReadOnlyList<StockReconciliationRowDto>> SearchAsync(StockReconciliationQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await RowsAsync(query.WarehouseId, query.ItemId, query.OnlyDifferences, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(ToDto)];
    }

    /// <summary>
    /// MM-BR-408: the rows with a difference over every warehouse and item, read in the caller's transaction. The month close runs
    /// only when there are none.
    /// </summary>
    public Task<IReadOnlyList<StockReconciliationRow>> CloseBlockersAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        RowsAsync(null, null, onlyDifferences: true, transaction, cancellationToken);

    private async Task<IReadOnlyList<StockReconciliationRow>> RowsAsync(
        long? warehouseId, long? itemId, bool onlyDifferences, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var balances = await repository.FindBalancesAsync(warehouseId, itemId, companyContext.CompanyId, transaction, cancellationToken);
        var items = await repository.FindItemsAsync(warehouseId, itemId, companyContext.CompanyId, transaction, cancellationToken);
        return StockReconciliationRules.Build(balances, items, onlyDifferences);
    }

    private static StockReconciliationRowDto ToDto(StockReconciliationRow r) =>
        new(r.Kind, r.ItemId, r.ItemCd, r.ItemName, r.WarehouseId, r.WarehouseCode, r.OnhandQty, r.LedgerQty, r.DiffQty);
}
