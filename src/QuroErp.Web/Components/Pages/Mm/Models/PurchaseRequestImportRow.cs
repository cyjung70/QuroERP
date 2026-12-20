using QuroErp.Contracts.Mm.PurchaseRequests;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// A purchase request line in the purchase order's "요청 가져오기" dialog (MM-BR-554): checked or not, and the quantity to take,
/// which starts at the remaining quantity and may be lowered, never raised above it.
/// </summary>
public sealed class PurchaseRequestImportRow(OpenPurchaseRequestLineDto line)
{
    public OpenPurchaseRequestLineDto Line { get; } = line;

    public bool Selected { get; set; }

    public decimal? Qty { get; set; } = line.RemainingQty;

    /// <summary>A quantity above 0 and at most the remaining quantity.</summary>
    public bool HasValidQty => Qty is > 0 && Qty <= Line.RemainingQty;
}
