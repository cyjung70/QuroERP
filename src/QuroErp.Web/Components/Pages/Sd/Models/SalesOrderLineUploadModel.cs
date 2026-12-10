using QuroErp.Contracts.Sd.SalesOrders;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// Sales order line upload record (SD-UC-044): the customer of the order whose price the lines get (SD-BR-021, SD-BR-401), the
/// file picked but not read yet and the line candidates the last file gave. Nothing here is saved; the sales order screen saves
/// the lines (SD-BR-021).
/// </summary>
public sealed class SalesOrderLineUploadModel
{
    public long CustomerId { get; set; }

    public string? CName { get; set; }

    public string? ShipName { get; set; }

    /// <summary>The customer's currency, empty for the base currency; the price and amount decimals follow it.</summary>
    public string? CurrencyCode { get; set; }

    /// <summary>The picked file; set until it is read, so leaving the screen asks first.</summary>
    public string? FileName { get; set; }

    public long FileSize { get; set; }

    /// <summary>Line candidates of the last file read, in file order, to add at the end of the sales order grid.</summary>
    public IReadOnlyList<SalesOrderUploadLineDto> Lines { get; set; } = [];
}
