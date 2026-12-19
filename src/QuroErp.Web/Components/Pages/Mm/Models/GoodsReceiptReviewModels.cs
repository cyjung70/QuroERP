using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// A goods receipt row of the review grid (/mm/goods-receipt-review, review-grid.md 2). The editable header fields are the reference
/// number and the remarks. Saved receipt lines cannot change (MM-BR-107), so the line grid is read only and a save sends the rest
/// of the receipt, its lines too, as it was read.
/// </summary>
public sealed class GoodsReceiptReviewRow : ReviewDocument
{
    private GoodsReceiptDto? _read;

    public string? RefNo { get; set; }

    public string? Remarks { get; set; }

    /// <summary>The receipt as read (null until read).</summary>
    public GoodsReceiptDto? Read => _read;

    public static GoodsReceiptReviewRow From(GoodsReceiptSummaryDto receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return new GoodsReceiptReviewRow
        {
            Id = receipt.Id,
            DocNo = receipt.GrNo,
            DocDt = receipt.GrDt,
            PartnerName = receipt.VendorName,
            CurrencyCode = receipt.CurrencyCode,
            TotalAmt = receipt.TotGrAmt,
            ConfirmStatus = receipt.ConfirmStatus,
        };
    }

    /// <summary>Keeps the read of the receipt; the header fields follow with <see cref="ReviewDocument.ApplyDetail"/>.</summary>
    public void Keep(GoodsReceiptDto receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        _read = receipt;
        SetRead(receipt.UpdatedAt, receipt.CanUnconfirm, receipt.ConfirmStatus, receipt.TotGrAmt);
    }

    public override void ApplyDetail()
    {
        if (_read is null)
        {
            return;
        }
        RefNo = _read.RefNo;
        Remarks = _read.Remarks;
    }

    /// <summary>
    /// The update request: the receipt as read with this row's header fields. A draft without a receipt date keeps it empty
    /// (BC-BR-604); the VAT included flag is sent as read, since it cannot change once a line is saved (BC-BR-551).
    /// </summary>
    /// <param name="confirmOverReceipt">The answer to MM-W-102, or null to let the API ask (MM-BR-102).</param>
    public SaveGoodsReceiptRequest ToRequest(bool? confirmOverReceipt)
    {
        var read = _read ?? throw new InvalidOperationException("The receipt is not read yet.");
        return new SaveGoodsReceiptRequest(
            read.VendorId,
            read.GrDt,
            read.WarehouseId,
            Clean(RefNo),
            Clean(Remarks),
            read.CurrencyCode,
            read.ExchangeRate,
            [.. read.Lines.OrderBy(l => l.Seq).Select(LineRequest)],
            read.UpdatedAt,
            confirmOverReceipt,
            read.TaxIncluded);
    }

    /// <summary>The lines of the read for the line grid.</summary>
    public IReadOnlyList<GoodsReceiptLine> Lines() =>
        _read is null ? [] : [.. _read.Lines.OrderBy(l => l.Seq).Select(l => GoodsReceiptLine.From(l, NoTaxCodes))];

    // A saved line goes back as it was stored, with its Id and Lot attributes (MM-BR-107, MM-BR-364)
    private static SaveGoodsReceiptLineRequest LineRequest(GoodsReceiptLineDto line) =>
        new(line.Id, line.ItemId, line.ItemName, line.WarehouseId, line.GrQty, line.GrPrc, line.TaxCodeId, line.Deductible,
            line.PurchaseOrderLineId, line.LocationId, line.SupplierLotNo, line.MfgDt, line.ExpiryDt, line.PalletQty);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // The line's tax code comes with the read
    private static readonly IReadOnlyDictionary<long, string> NoTaxCodes = new Dictionary<long, string>();
}
