using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Common.Posting;

/// <summary>A taxed part of a document line: its tax code, supply and tax amounts, and (supplier invoice) deductibility.</summary>
public sealed record PostingTaxPart(long TaxCodeId, decimal SupplyAmt, decimal TaxAmt, bool? Deductible = null);

/// <summary>What the publisher reads to finish the lines: the item ids and the source lines whose header id is missing.</summary>
public sealed record PostingReferenceQuery(IReadOnlyCollection<long> ItemIds, IReadOnlyCollection<PostingSourceLine> SourceLines);

/// <summary>A source document line whose header the publisher reads: GR, SO or SH and the line id.</summary>
public sealed record PostingSourceLine(string DocType, long LineId);

/// <summary>A source document header: id and number.</summary>
public sealed record PostingSourceHeader(long DocId, string DocNo);

/// <summary>
/// What the lines are finished with: the company's base currency and its decimals, the service items of the payload, and the
/// headers of the source lines.
/// </summary>
public sealed record PostingReferences(
    string BaseCurrencyCode, int BaseCurrencyDecimals, IReadOnlySet<long> ServiceItemIds,
    IReadOnlyDictionary<PostingSourceLine, PostingSourceHeader> SourceHeaders);

/// <summary>Builds and finishes the payload lines of posting-events.md 5.1.</summary>
public static class PostingLines
{
    /// <summary>One STOCK line per movement, in the base currency (Amt = BaseAmt = the movement amount), of the given document.</summary>
    public static IReadOnlyList<PostingLine> Stock(IEnumerable<GoodsMovement> movements, PostingSource document) =>
        [.. movements.Select((m, i) => new PostingLine(i + 1, m.ItemId, null, m.Qty, m.Prc, m.Amount)
        {
            TxItem = PostingTxItems.Stock,
            WarehouseId = m.WarehouseId,
            BaseAmt = m.Amount,
        }.From(document))];

    /// <summary>The cost (base currency, signed) of the movements a document line wrote: the movements of its seq.</summary>
    public static decimal StockAmount(IEnumerable<GoodsMovement> movements, int seq) =>
        movements.Where(m => m.RefSeq == seq).Sum(m => m.Amount);

    /// <summary>
    /// The TAX lines of a document: one per tax code (and deductibility on a supplier invoice), numbered from firstSeq, with the
    /// summed tax as Amt and the summed supply amount as TaxBaseAmt.
    /// </summary>
    public static IReadOnlyList<PostingLine> Tax(
        IEnumerable<PostingTaxPart> parts, int firstSeq, PostingSource document, long? partnerId) =>
        [.. parts.GroupBy(p => (p.TaxCodeId, p.Deductible))
            .OrderBy(g => g.Key.TaxCodeId).ThenByDescending(g => g.Key.Deductible)
            .Select((g, i) => new PostingLine(firstSeq + i, null, null, null, null, g.Sum(p => p.TaxAmt), TaxCodeId: g.Key.TaxCodeId)
            {
                TxItem = PostingTxItems.Tax,
                PartnerId = partnerId,
                TaxBaseAmt = g.Sum(p => p.SupplyAmt),
                Deductible = g.Key.Deductible,
            }.From(document))];

    /// <summary>The next seq after the lines.</summary>
    public static int NextSeq(IEnumerable<PostingLine> lines) => lines.Select(l => l.Seq).DefaultIfEmpty(0).Max() + 1;

    /// <summary>What the publisher has to read for the payload.</summary>
    public static PostingReferenceQuery Query(PostingPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return new(
            [.. payload.Lines.Where(l => l.TxItem == PostingTxItems.Goods).Select(l => l.ItemId).OfType<long>().Distinct()],
            [.. payload.Lines
                .Where(l => l.SourceDocId is null && l.SourceDocType is not null && l.SourceLineId is not null)
                .Select(l => new PostingSourceLine(l.SourceDocType!, l.SourceLineId!.Value)).Distinct()]);
    }

    /// <summary>
    /// Finishes the lines: a GOODS line of a service item becomes SERVICE, a source line gets its header id and number, a line
    /// without a partner gets the payload's, and a line without BaseAmt gets Amt × the exchange rate rounded to the base currency
    /// (Amt itself when the payload has no rate).
    /// </summary>
    public static PostingPayload Complete(PostingPayload payload, PostingReferences references)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(references);
        return payload with
        {
            Lines = [.. payload.Lines.Select(line =>
            {
                if (line.TxItem == PostingTxItems.Goods && line.ItemId is { } itemId && references.ServiceItemIds.Contains(itemId))
                {
                    line = line with { TxItem = PostingTxItems.Service };
                }
                if (line.SourceDocId is null && line.SourceDocType is { } type && line.SourceLineId is { } lineId
                    && references.SourceHeaders.TryGetValue(new(type, lineId), out var header))
                {
                    line = line with { SourceDocId = header.DocId, SourceDocNo = header.DocNo };
                }
                if (line.PartnerId is null && payload.PartnerId is { } partnerId)
                {
                    line = line with { PartnerId = partnerId };
                }
                if (line.BaseAmt is null && line.Amt is { } amt)
                {
                    line = line with
                    {
                        BaseAmt = payload.ExchangeRate is { } rate
                            ? Math.Round(amt * rate, references.BaseCurrencyDecimals, MidpointRounding.AwayFromZero)
                            : amt,
                    };
                }
                return line;
            })],
        };
    }
}
