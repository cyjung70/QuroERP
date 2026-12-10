using System.Data;
using QuroErp.Contracts.Mm.StockCounts;

namespace QuroErp.Application.Mm.StockCounts;

/// <summary>List conditions of mm_stock_count, already trimmed and in upper case, with at most Limit rows.</summary>
public sealed record StockCountFilter(DateOnly? From, DateOnly? To, string? CtNo, long? WarehouseId, int Limit);

/// <summary>Count sheet conditions: ValidFlag null lists items in use and not in use (MM-BR-301).</summary>
public sealed record StockCountSheetFilter(long WarehouseId, DateOnly CtDt, string? ItemClass, long? ItemId, string? ValidFlag);

/// <summary>One mm_stock_count row with its warehouse code, line count and difference amount.</summary>
public sealed record StockCountRow(
    long Id, string CtNo, DateOnly CtDt, long WarehouseId, string WarehouseCode, int LineCount, decimal DifAmt, string? Remarks,
    DateTimeOffset UpdatedAt)
{
    public StockCountSummaryDto ToSummary() => new(Id, CtNo, CtDt, WarehouseId, WarehouseCode, LineCount, DifAmt, Remarks, UpdatedAt);
}

/// <summary>A count header to insert.</summary>
public sealed record StockCountHeader(DateOnly CtDt, long WarehouseId, string? Remarks);

/// <summary>A new mm_stock_count_line row.</summary>
public sealed record NewStockCountLine(
    int Seq, long ItemId, long LocationId, long LotId, decimal OldQty, decimal OldAmt, decimal NewQty, decimal NewAmt, decimal DifQty,
    decimal DifAmt, decimal Prc);

/// <summary>A warehouse a count can name: its code and whether it is in use.</summary>
public sealed record StockCountWarehouse(long Id, string WarehouseCode, bool InUse);

/// <summary>The book qty and amount of one stock key in the count warehouse at the end of the count date (MM-BR-302).</summary>
public sealed record StockCountBook(long ItemId, long LocationId, long LotId, decimal Qty, decimal Amt);

/// <summary>mm_stock_count and mm_stock_count_line of the signed-in company, and the book stock they are counted against.</summary>
public interface IStockCountRepository
{
    Task<IReadOnlyList<StockCountRow>> SearchAsync(StockCountFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The row, locked when forUpdate so two changes of one count wait for each other.</summary>
    Task<StockCountRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The lines in seq order.</summary>
    Task<IReadOnlyList<StockCountLineDto>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<StockCountWarehouse?> FindWarehouseAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// MM-BR-301, MM-BR-302: every countable item (not a service or Kit) of the filter, with the book qty and amount of each of its
    /// Location and Lot keys in the warehouse at the end of CtDt that is not zero; an item with none has one row at '*', '*'.
    /// </summary>
    Task<IReadOnlyList<StockCountSheetLineDto>> FindSheetAsync(
        StockCountSheetFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>MM-BR-302: the book qty and amount of each key (item, Location, Lot) in the warehouse at the end of ctDt, 0 when none.</summary>
    Task<IReadOnlyList<StockCountBook>> FindBookAsync(
        long warehouseId, DateOnly ctDt, IReadOnlyCollection<(long ItemId, long LocationId, long LotId)> keys, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken);

    Task<long> InsertAsync(string ctNo, StockCountHeader header, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task InsertLinesAsync(long id, IReadOnlyList<NewStockCountLine> lines, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>MM-BR-307: writes the remarks only; false when updatedAt is no longer the stored one.</summary>
    Task<bool> UpdateRemarksAsync(
        long id, string? remarks, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the count and its lines; false when updatedAt is no longer the stored one.</summary>
    Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The ids of the original movements of the count number that are not reversed yet, in id order.</summary>
    Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(string ctNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
