using System.Data;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Mm.Reports;

/// <summary>
/// Item conditions of the inventory statement. Valid is the item's use flag Y or N, or null for every item. WarehouseId limits the
/// quantities to one warehouse. ItemCdPrefix is the start of the item code (detail only).
/// </summary>
public sealed record InventoryStatementFilter(string? ItemType, string? ItemClass, string? Valid, long? WarehouseId, string? ItemCdPrefix);

/// <summary>Reads of the inventory statement (MM-UC-014, MM-UC-015). Every read is the signed-in company's.</summary>
public interface IInventoryStatementRepository
{
    /// <summary>The company's last closed month (yyyyMM), or null.</summary>
    Task<string?> FindCloseYearMonthAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The code of the company's warehouse, or null.</summary>
    Task<string?> FindWarehouseCodeAsync(long warehouseId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The items that match the filter with their opening qty, stock amount and sales amount, and the net qty per item and
    /// movement type in the period (MM-BR-604, MM-BR-657).
    /// </summary>
    Task<(IReadOnlyList<InventoryStatementItem> Items, IReadOnlyList<InventoryStatementMovement> Movements)> FindAsync(
        InventoryStatementFilter filter, InventoryStatementPeriod period, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);
}

/// <summary>
/// Inventory statement (MM-UC-014) and its detail by item (MM-UC-015): opening, purchase, sales, other, closing, F.O.B, stock and
/// sales amounts by item class or item (MM-BR-657, MM-BR-658). Read only. The screen, PDF and Excel use these rows.
/// </summary>
public sealed class InventoryStatementService(
    IInventoryStatementRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext, IBusinessClock clock)
{
    /// <summary>The summary rows, one per item class.</summary>
    public Task<IReadOnlyList<InventoryStatementRowDto>> SummaryAsync(InventoryStatementQuery query, CancellationToken cancellationToken) =>
        LoadAsync(query, detail: false, cancellationToken);

    /// <summary>The detail rows, one per item of the item class.</summary>
    /// <exception cref="BadRequestException">Common-E-005 (itemClass) when no item class is given (MM-BR-658).</exception>
    public Task<IReadOnlyList<InventoryStatementRowDto>> DetailAsync(InventoryStatementQuery query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.ItemClass))
        {
            throw new BadRequestException(InventoryStatementRules.RequiredCode, "itemClass");
        }
        return LoadAsync(query, detail: true, cancellationToken);
    }

    /// <summary>The report date of the query: the given date, or today in the company time zone (MM-BR-657, MM-UC-014-T02).</summary>
    public DateOnly ReportDateOf(InventoryStatementQuery query) => query.CurDt ?? clock.Today();

    private async Task<IReadOnlyList<InventoryStatementRowDto>> LoadAsync(
        InventoryStatementQuery query, bool detail, CancellationToken cancellationToken)
    {
        var filter = new InventoryStatementFilter(
            Clean(query.ItemType),
            Clean(query.ItemClass),
            Clean(query.ValidFlag)?.ToUpperInvariant() is "Y" or "N" ? query.ValidFlag!.Trim().ToUpperInvariant() : null,
            query.WarehouseId,
            detail ? Clean(query.ItemCd)?.ToUpperInvariant() : null);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var closeYearMonth = await repository.FindCloseYearMonthAsync(companyContext.CompanyId, tx, cancellationToken);
        var period = InventoryStatementPeriod.Of(ReportDateOf(query), closeYearMonth);
        var (items, movements) = await repository.FindAsync(filter, period, companyContext.CompanyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return
        [
            .. InventoryStatementRules.Build(items, movements, detail).Select(r => new InventoryStatementRowDto(
                r.ItemClass, r.ItemId, r.ItemCd, r.ItemName, r.CarryOverQty, r.PurchaseQty, r.SalesQty, r.DiffQty, r.OnhandQty, r.FobAmt,
                r.StockAmt, r.SalesAmt)),
        ];
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
