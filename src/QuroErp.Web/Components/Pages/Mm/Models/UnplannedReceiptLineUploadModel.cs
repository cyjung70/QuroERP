using QuroErp.Contracts.Mm.UnplannedReceipts;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// Unplanned receipt line upload record (MM-UC-024): the header warehouse every line gets (MM-BR-211), the file picked but not read
/// yet and the lines the last file gave. Nothing here is saved; the unplanned receipt screen saves the lines.
/// </summary>
public sealed class UnplannedReceiptLineUploadModel
{
    public long WarehouseId { get; set; }

    public string? WarehouseCode { get; set; }

    public string? WarehouseName { get; set; }

    /// <summary>The picked file; set until it is read, so leaving the screen asks first.</summary>
    public string? FileName { get; set; }

    public long FileSize { get; set; }

    /// <summary>Lines of the last file read, in file order, to add to the unplanned receipt grid.</summary>
    public IReadOnlyList<UnplannedReceiptUploadLineDto> Lines { get; set; } = [];
}
