using System.Data;
using QuroErp.Contracts.Mm.UnplannedReceipts;
using QuroErp.Domain.Mm.UnplannedReceipts;

namespace QuroErp.Application.Mm.UnplannedReceipts;

/// <summary>List conditions of mm_unplanned_receipt, already trimmed and in upper case, with at most Limit rows.</summary>
public sealed record UnplannedReceiptFilter(DateOnly? From, DateOnly? To, string? UrNo, long? WarehouseId, string? Dept, int Limit);

/// <summary>One mm_unplanned_receipt row with its warehouse code, line count and amount.</summary>
public sealed record UnplannedReceiptRow(
    long Id, string UrNo, DateOnly UrDt, string? Dept, string? Requestor, string? Remarks, long WarehouseId, string WarehouseCode,
    int LineCount, decimal TotAmt, DateTimeOffset UpdatedAt, DateTimeOffset CreatedAt, string CreatedBy, string UpdatedBy)
{
    public UnplannedReceiptSummaryDto ToSummary() =>
        new(Id, UrNo, UrDt, Dept, Requestor, Remarks, WarehouseId, WarehouseCode, LineCount, TotAmt, UpdatedAt);
}

/// <summary>A new mm_unplanned_receipt_line row. LocationId and LotId null are the '*' Location of the warehouse and Lot of the item.</summary>
public sealed record NewUnplannedReceiptLine(
    int Seq, long ItemId, decimal UrQty, decimal UrAmt, long WarehouseId, long? LocationId, long? LotId);

/// <summary>An item a line or a file row names, with its code, name, unit, type and valid flag.</summary>
public sealed record UnplannedReceiptItemRow(long Id, string ItemCd, string? ItemName, string? Unit, string? Type, string? ValidFlag)
{
    public UnplannedReceiptItem ToItem() => new(Id, ItemCd, Type, ValidFlag);
}

/// <summary>A warehouse a receipt can name: its code and whether it is in use.</summary>
public sealed record UnplannedReceiptWarehouse(long Id, string WarehouseCode, bool InUse);

/// <summary>mm_unplanned_receipt and mm_unplanned_receipt_line of the signed-in company (MM-BR-201~208).</summary>
public interface IUnplannedReceiptRepository
{
    Task<IReadOnlyList<UnplannedReceiptRow>> SearchAsync(
        UnplannedReceiptFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The row, locked when forUpdate so two changes of one receipt wait for each other.</summary>
    Task<UnplannedReceiptRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The lines in seq order, each with the item's stock in its warehouse now.</summary>
    Task<IReadOnlyList<UnplannedReceiptLineDto>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<IReadOnlyList<UnplannedReceiptItemRow>> FindItemsAsync(
        IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The items with these codes (upper case).</summary>
    Task<IReadOnlyList<UnplannedReceiptItemRow>> FindItemsByCodeAsync(
        IReadOnlyCollection<string> itemCds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<IReadOnlyList<UnplannedReceiptWarehouse>> FindWarehousesAsync(
        IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The user's default warehouse when it is in use and not the consignment one, else the company's default.</summary>
    Task<long?> FindDefaultWarehouseAsync(string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<long> InsertAsync(string urNo, UnplannedReceiptHeader header, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Writes the header over the stored one and deletes the given lines; false when updatedAt is no longer the stored one.</summary>
    Task<bool> UpdateAsync(
        long id, UnplannedReceiptHeader header, IReadOnlyCollection<long> deletedLineIds, DateTimeOffset updatedAt, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task InsertLinesAsync(
        long id, IReadOnlyList<NewUnplannedReceiptLine> lines, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the receipt and its lines; false when updatedAt is no longer the stored one.</summary>
    Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The ids of the original movements of the receipt number that are not reversed yet, in id order: of the given line numbers, or of
    /// every line when seqs is null.
    /// </summary>
    Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        string urNo, IReadOnlyCollection<int>? seqs, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
