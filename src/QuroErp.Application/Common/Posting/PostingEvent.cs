using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Common.Posting;

/// <summary>
/// A posting event a business service writes in its save transaction (posting-events.md). DocType is the document number type
/// (GR, SH, DN, CM, …), DocId the document header id, EventDt the business date. The payload holds the stored values of the
/// document: amounts are never computed again for the event.
/// </summary>
public sealed record PostingEvent(string EventType, string DocType, long DocId, string DocNo, DateOnly EventDt, PostingPayload Payload);

/// <summary>
/// What a posting event carries: the partner (customer or vendor), currency and exchange rate, the header amounts as stored
/// (document currency, and TotalBaseAmt in the base currency), the lines, and the stock movements the save wrote with their cost in
/// the base currency. A value the document does not have is left out of the JSON.
/// </summary>
public sealed record PostingPayload(
    long? PartnerId, string? CurrencyCode, decimal? ExchangeRate, decimal? SupplyAmt, decimal? TaxAmt, decimal? TotalAmt,
    decimal? TotalBaseAmt, IReadOnlyList<PostingLine> Lines, IReadOnlyList<PostingMovement> Movements)
{
    /// <summary>Only stock movements: a document whose stock moves at cost and has no amounts of its own (a transfer, an assembly).</summary>
    public static PostingPayload OfMovements(IEnumerable<GoodsMovement> movements) =>
        new(null, null, null, null, null, null, null, [], PostingMovement.Of(movements));
}

/// <summary>
/// A document line as stored. DocumentId names the invoice or Credit Memo a payment, receipt or application line clears; Amt is the
/// line amount in the document currency; null when the line stores none (a shipment).
/// </summary>
public sealed record PostingLine(
    int Seq, long? ItemId, long? DocumentId, decimal? Qty, decimal? Prc, decimal? Amt, decimal? SupplyAmt = null, decimal? TaxAmt = null,
    long? TaxCodeId = null, decimal? DcAmt = null, decimal? FxDiffBaseAmt = null);

/// <summary>A stock movement as written (mm_goods_movement): a reversal has the opposite quantity and amount.</summary>
public sealed record PostingMovement(
    long Id, string MovType, DateOnly MovementDt, long ItemId, long WarehouseId, long? LocationId, long? LotId, decimal Qty,
    decimal Prc, decimal Amount)
{
    public static IReadOnlyList<PostingMovement> Of(IEnumerable<GoodsMovement> movements) =>
        [.. movements.Select(m => new PostingMovement(
            m.Id, m.MovType, m.DocumentDt, m.ItemId, m.WarehouseId, m.LocationId, m.LotId, m.Qty, m.Prc, m.Amount))];
}
