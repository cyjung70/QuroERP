using System.Data;

namespace QuroErp.Application.Mm.UnplannedReceipts;

/// <summary>An item a line file names (bc_item).</summary>
public sealed record UnplannedReceiptItemRow(long Id, string ItemCd, string? ItemName, string? ItemType, string? Unit, string? ValidFlag);

public interface IUnplannedReceiptLineUploadRepository
{
    /// <summary>The company's items with these codes (upper case).</summary>
    Task<IReadOnlyList<UnplannedReceiptItemRow>> FindItemsAsync(
        IReadOnlyCollection<string> itemCds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
