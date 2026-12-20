using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// A shipment row of the review grid (/sd/shipment-review, review-grid.md 2). The editable header fields are the ship via and the
/// remarks; a save sends the rest of the shipment as it was read.
/// </summary>
public sealed class ShipmentReviewRow : ReviewDocument
{
    private ShipmentDto? _read;

    public string? ShipVia { get; set; }

    public string? Remarks { get; set; }

    /// <summary>The shipment as read (null until read).</summary>
    public ShipmentDto? Read => _read;

    public static ShipmentReviewRow From(ShipmentSummaryDto shipment) => new()
    {
        Id = shipment.Id,
        DocNo = shipment.ShipNo,
        DocDt = shipment.ShipDt,
        PartnerName = shipment.CustomerName,
        CurrencyCode = shipment.CurrencyCode,
        TotalAmt = shipment.ShipAmt,
        ConfirmStatus = shipment.ConfirmStatus,
    };

    /// <summary>Keeps the read of the shipment; the header fields follow with <see cref="ReviewDocument.ApplyDetail"/>.</summary>
    public void Keep(ShipmentDto shipment)
    {
        ArgumentNullException.ThrowIfNull(shipment);
        _read = shipment;
        // The read has no amount of its own (the list calculates it), so the row keeps the list's until the next search
        SetRead(shipment.UpdatedAt, shipment.CanUnconfirm, shipment.ConfirmStatus, TotalAmt);
    }

    public override void ApplyDetail()
    {
        if (_read is null)
        {
            return;
        }
        ShipVia = _read.ShipVia;
        Remarks = _read.Remarks;
    }

    /// <summary>The update request: the shipment as read with this row's header fields and the lines given (the read's when null).</summary>
    public SaveShipmentRequest ToRequest(IReadOnlyList<ShipmentLine>? lines, bool? confirmCreditLimit)
    {
        var read = _read ?? throw new InvalidOperationException("The shipment is not read yet.");
        var header = ShipmentHeader.From(read, new Dictionary<long, string>());
        header.ShipVia = ShipVia;
        header.Remarks = Remarks;
        return header.ToRequest(isNew: false, read.WarehouseId, lines ?? Lines(), confirmCreditLimit);
    }

    /// <summary>The lines of the read for the line grid; a Kit's components are not lines of their own.</summary>
    public IReadOnlyList<ShipmentLine> Lines() =>
        _read is null ? [] : [.. _read.Lines.OrderBy(l => l.Seq).Select(ShipmentLine.From)];
}
