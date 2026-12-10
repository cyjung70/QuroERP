using QuroErp.Contracts.Sd.SalesOrders;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// Sales order barcode upload record (SD-UC-045): the customer whose prices the lines get (SD-BR-020, SD-BR-021), the file picked
/// but not read yet and the lines the last file gave. Nothing here is saved; the sales order screen saves the lines.
/// </summary>
public sealed class SalesOrderBarcodeUploadModel
{
    public long CustomerId { get; set; }

    public string? CName { get; set; }

    /// <summary>The picked file; set until it is read, so leaving the screen asks first.</summary>
    public string? FileName { get; set; }

    public long FileSize { get; set; }

    /// <summary>Lines of the last file read, in file order, to add at the end of the sales order grid.</summary>
    public IReadOnlyList<SalesOrderLineDefaultsDto> Lines { get; set; } = [];
}
