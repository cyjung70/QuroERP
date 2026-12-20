using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// A sales order row of the review grid (/sd/sales-order-review, review-grid.md 2). The editable header fields are the expected
/// ship date and the remarks; a save sends the rest of the order as it was read.
/// </summary>
public sealed class SalesOrderReviewRow : ReviewDocument
{
    private SalesOrderDto? _read;

    public DateOnly? ExpShipDt { get; set; }

    public string? Remarks { get; set; }

    /// <summary>The order as read (null until read).</summary>
    public SalesOrderDto? Read => _read;

    public static SalesOrderReviewRow From(SalesOrderSummaryDto order) => new()
    {
        Id = order.Id,
        DocNo = order.SoNo,
        DocDt = order.SoDt,
        PartnerName = order.CustomerName,
        CurrencyCode = order.CurrencyCode,
        TotalAmt = order.TotSoAmt,
        ConfirmStatus = order.ConfirmStatus,
    };

    /// <summary>Keeps the read of the order; the header fields follow with <see cref="ReviewDocument.ApplyDetail"/>.</summary>
    public void Keep(SalesOrderDto order)
    {
        ArgumentNullException.ThrowIfNull(order);
        _read = order;
        SetRead(order.UpdatedAt, order.CanUnconfirm, order.ConfirmStatus, order.TotSoAmt);
    }

    public override void ApplyDetail()
    {
        if (_read is null)
        {
            return;
        }
        ExpShipDt = _read.ExpShipDt;
        Remarks = _read.Remarks;
    }

    /// <summary>
    /// The update request: the order as read with this row's header fields and the lines given (the read's lines when null). The
    /// questions about copying the ship-to and the price level are answered no: the review changes only the order.
    /// </summary>
    public SaveSalesOrderRequest ToRequest(IReadOnlyList<SalesOrderLine>? lines, bool? confirmCreditLimit)
    {
        var read = _read ?? throw new InvalidOperationException("The order is not read yet.");
        var header = SalesOrderHeader.From(read, null);
        header.ExpShipDt = ExpShipDt;
        header.Remarks = Remarks;
        var kept = lines ?? [.. read.Lines.OrderBy(l => l.Seq).Select(l => SalesOrderLine.From(l, NoTaxCodes))];
        return header.ToRequest(isNew: false, kept, new SalesOrderSaveAnswers(false, false, confirmCreditLimit));
    }

    /// <summary>The lines of the read for the line grid.</summary>
    public IReadOnlyList<SalesOrderLine> Lines() =>
        _read is null ? [] : [.. _read.Lines.OrderBy(l => l.Seq).Select(l => SalesOrderLine.From(l, NoTaxCodes))];

    // The line grid shows no tax code; the request sends the line's tax code id as read
    private static readonly IReadOnlyDictionary<long, string> NoTaxCodes = new Dictionary<long, string>();
}
