using System.Globalization;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Sd.Quotations;

/// <summary>
/// A quotation line a sales order line takes or already took, with its quotation: customer, currency, stored status and valid_to,
/// and the line's item, quantity, price, discount, tax code and converted quantity (all sales orders). TaxIncluded is the
/// quotation's VAT included flag (BC-BR-550).
/// </summary>
public sealed record QuotationSourceLine(
    long Id, long QuotationId, string QuotationNo, long CustomerId, string CurrencyCode, string Status, DateOnly ValidTo, int Seq, long ItemId,
    decimal Qty, decimal Prc, string? DcCd, decimal DcRate, long TaxCodeId, decimal ConvertedQty, bool TaxIncluded = false);

/// <summary>
/// What one sales order takes from a quotation line before and after the save: the summed quantities of its lines linked to the
/// quotation line, and the items of the linked lines after the save.
/// </summary>
public sealed record QuotationTake(long QuotationLineId, IReadOnlyCollection<long> ItemIds, decimal OldQty, decimal NewQty);

/// <summary>
/// Sales order lines taken from quotation lines (SD-BR-657, SD-BR-658). A quotation line can be split over several sales orders;
/// its converted quantity is the sum of the linked sales order line quantities.
/// </summary>
public static class QuotationConversion
{
    /// <summary>
    /// The quotation line cannot be taken: another customer or currency, a quotation that is not open (expired, lost or converted),
    /// another item, or more than the remaining quantity (SD-BR-657). Args: quotation no, line seq.
    /// </summary>
    public const string NotImportableCode = "SD-E-657";

    /// <summary>SD-BR-657: what is left to take, quantity − converted quantity (never below 0).</summary>
    public static decimal RemainingQty(decimal qty, decimal convertedQty) => Math.Max(0m, qty - convertedQty);

    /// <summary>
    /// SD-BR-657: the quotation is OP (not lost, valid_to not before today) for the order's customer and currency. Whether the line has
    /// quantity left is checked separately.
    /// </summary>
    public static bool IsOpenFor(QuotationSourceLine source, long customerId, string currencyCode, DateOnly today) =>
        source.CustomerId == customerId && source.CurrencyCode == currencyCode && source.Status == QuotationStatus.Open && source.ValidTo >= today;

    /// <summary>
    /// SD-BR-657, SD-BR-658: checks what one sales order save takes from each quotation line. The quantity this order took before
    /// counts as its own, not as taken by others. A linked line keeps the quotation line's item. A take that grows needs an open
    /// quotation and enough remaining quantity; a take that stays or shrinks is allowed on any quotation, so an order made from a
    /// quotation that has since expired can still be changed or have lines removed.
    /// </summary>
    /// <exception cref="DomainException">SD-E-657.</exception>
    public static void EnsureTakes(
        IReadOnlyList<QuotationTake> takes, IReadOnlyDictionary<long, QuotationSourceLine> sources, long customerId, string currencyCode,
        DateOnly today)
    {
        foreach (var take in takes.Where(t => t.NewQty > 0))
        {
            if (!sources.TryGetValue(take.QuotationLineId, out var source))
            {
                throw new DomainException(NotImportableCode, take.QuotationLineId.ToString(CultureInfo.InvariantCulture), 0);
            }
            var takenByOthers = source.ConvertedQty - take.OldQty;
            var grows = take.NewQty > take.OldQty;
            if (take.ItemIds.Any(i => i != source.ItemId)
                || (grows && (!IsOpenFor(source, customerId, currencyCode, today) || take.NewQty > source.Qty - takenByOthers)))
            {
                throw new DomainException(NotImportableCode, source.QuotationNo, source.Seq);
            }
        }
    }
}
