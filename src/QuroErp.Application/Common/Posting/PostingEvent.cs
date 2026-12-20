using System.Text.Json.Serialization;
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
    /// <summary>
    /// Only stock movements: a document whose stock moves at cost and has no amounts of its own (a transfer, an assembly, a count).
    /// Every movement is a STOCK line of the document itself (posting-events.md 5.1).
    /// </summary>
    public static PostingPayload OfMovements(IEnumerable<GoodsMovement> movements, PostingSource document)
    {
        var list = movements.ToList();
        return new(null, null, null, null, null, null, null, PostingLines.Stock(list, document), PostingMovement.Of(list));
    }
}

/// <summary>
/// A document line as stored. DocumentId names the invoice or Credit Memo a payment, receipt or application line clears; Amt is the
/// line amount in the document currency.
/// <para>
/// The common fields of posting-events.md 5.1: the source document of the line (the event document itself when it has none),
/// the txItem code (<see cref="PostingTxItems"/>), the partner and warehouse, the amount in the base currency (BaseAmt; the
/// publisher fills it from Amt and the exchange rate when the builder leaves it out), and for a TAX line its tax base and, on a
/// supplier invoice, whether it is deductible.
/// </para>
/// </summary>
public sealed record PostingLine(
    int Seq, long? ItemId, long? DocumentId, decimal? Qty, decimal? Prc, decimal? Amt, decimal? SupplyAmt = null, decimal? TaxAmt = null,
    long? TaxCodeId = null, decimal? DcAmt = null, decimal? FxDiffBaseAmt = null)
{
    public string? SourceDocType { get; init; }

    public long? SourceDocId { get; init; }

    public string? SourceDocNo { get; init; }

    /// <summary>The source document line id; written as null when there is none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public long? SourceLineId { get; init; }

    public string? TxItem { get; init; }

    public long? PartnerId { get; init; }

    public long? WarehouseId { get; init; }

    public decimal? BaseAmt { get; init; }

    /// <summary>A supplier invoice TAX line: whether its input tax is deductible. Left out on every other line.</summary>
    public bool? Deductible { get; init; }

    /// <summary>A TAX line: the supply amount (document currency, signed) its tax is on. Left out on every other line.</summary>
    public decimal? TaxBaseAmt { get; init; }

    /// <summary>The line with its source document.</summary>
    public PostingLine From(PostingSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return this with { SourceDocType = source.DocType, SourceDocId = source.DocId, SourceDocNo = source.DocNo, SourceLineId = source.LineId };
    }
}

/// <summary>
/// The source document of a payload line. DocId may be left out when LineId names a line of a goods receipt (GR), sales order
/// (SO) or shipment (SH): the publisher reads the header of that line.
/// </summary>
public sealed record PostingSource(string DocType, long? DocId, string? DocNo, long? LineId = null)
{
    /// <summary>A line of the given document.</summary>
    public PostingSource Line(long? lineId) => this with { LineId = lineId };
}

/// <summary>A stock movement as written (mm_goods_movement): a reversal has the opposite quantity and amount.</summary>
public sealed record PostingMovement(
    long Id, string MovType, DateOnly MovementDt, long ItemId, long WarehouseId, long? LocationId, long? LotId, decimal Qty,
    decimal Prc, decimal Amount)
{
    public static IReadOnlyList<PostingMovement> Of(IEnumerable<GoodsMovement> movements) =>
        [.. movements.Select(m => new PostingMovement(
            m.Id, m.MovType, m.DocumentDt, m.ItemId, m.WarehouseId, m.LocationId, m.LotId, m.Qty, m.Prc, m.Amount))];
}
