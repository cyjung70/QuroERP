using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.Lots;
using QuroErp.Domain.Sd.Shipments;

namespace QuroErp.Domain.Sd.SalesReturns;

/// <summary>The shipment a sales return takes its lines from, read while it is locked (SD-BR-551, SD-BR-554).</summary>
public sealed record ReturnShipment(
    long Id, string ShipNo, long CustomerId, string Status, DateOnly ShipDt, long BusinessPlaceId, string CurrencyCode,
    string ConfirmStatus = DocumentConfirmStatus.Confirmed);

/// <summary>
/// A shipment line as a sales return reads it while its shipment is locked. ReturnedQty and ReturnedUnbilledQty are the line's running
/// totals over the returns that are not void (SD-BR-553, SD-BR-556). LotNo is the line's lot, '*' without one.
/// </summary>
public sealed record ReturnShipmentLine(
    long Id, long ShipmentId, int Seq, long ItemId, string ItemCd, string? ItemType, bool LotManaged, long WarehouseId,
    long LocationId, long LotId, string? LotNo, decimal ShipQty, decimal BilledQty, decimal ReturnedQty, decimal ReturnedUnbilledQty)
{
    /// <summary>SD-BR-553: shipped qty − qty of the returns that are not void.</summary>
    public decimal ReturnableQty => ShipQty - ReturnedQty;

    /// <summary>SD-BR-556: shipped qty − billed qty − qty returns already took off the qty left to bill.</summary>
    public decimal UnbilledQty => ShipQty - BilledQty - ReturnedUnbilledQty;
}

/// <summary>
/// An issue movement of a shipment line that is still in force: the line's own item, or a Kit component (SetItemId = the Kit).
/// Qty is the issued qty, above 0; Prc the cost it left at (SD-BR-555).
/// </summary>
public sealed record ShipmentIssue(
    long Id, int RefSeq, long ItemId, long? SetItemId, decimal Qty, decimal Prc, long LocationId, long LotId);

/// <summary>
/// A line the user enters: the shipment line, the warehouse the stock comes back to (null = the shipment line's) and the qty
/// (SD-BR-553, SD-BR-555). LotNo names the lot of a lot-managed item; null or blank is the shipment line's lot (MM-BR-359).
/// </summary>
public sealed record SalesReturnLineInput(long ShipmentLineId, long? WarehouseId, decimal ReturnQty, string? LotNo = null);

/// <summary>One stock receipt (RT) a return line posts: an item at a price into a warehouse, Location and lot (SD-BR-555).</summary>
/// <param name="SetItemId">The Kit a component comes back for, null for the line's own item (MM-BR-007).</param>
/// <param name="LocationId">Null for Location '*' of the warehouse.</param>
/// <param name="LotId">The lot to take, or null with LotNo for a lot the user names.</param>
public sealed record ReturnReceipt(
    int Seq, long ItemId, long? SetItemId, long WarehouseId, long? LocationId, long? LotId, string? LotNo, decimal Qty, decimal Prc);

/// <summary>
/// A checked return line: it comes back into WarehouseId with the receipts it posts (SD-BR-555). UnbilledQty is the part taken off
/// the qty left to bill, CreditQty the rest a Credit Memo gives back (SD-BR-556). CostPrc is the cost one unit comes back at.
/// </summary>
public sealed record SalesReturnLine(
    int Seq, long ShipmentLineId, long ItemId, long WarehouseId, long? LocationId, long LotId, decimal ReturnQty, decimal UnbilledQty,
    decimal CreditQty, decimal CostPrc, IReadOnlyList<ReturnReceipt> Receipts);

/// <summary>
/// An invoice line that billed a shipment line: where an automatic Credit Memo takes its price, tax and rate from (SD-BR-557,
/// SD-BR-231). The newest invoice comes first.
/// </summary>
public sealed record CreditSource(
    long ShipmentLineId, long SalesInvoiceId, string DnNo, DateOnly DnDt, string CurrencyCode, decimal ExchangeRate, decimal Qty,
    decimal Prc, decimal DcRate, long TaxCodeId, long WarehouseId, string? Rep, bool TaxIncluded = false);

/// <summary>The part of a return line's Credit qty one source invoice line gives back.</summary>
public sealed record CreditPick(CreditSource Source, decimal Qty);

/// <summary>Sales return status (sd_sales_return.status, SD-BR-559).</summary>
public static class SalesReturnStatus
{
    /// <summary>Saved.</summary>
    public const string Open = "OP";

    /// <summary>Void.</summary>
    public const string Void = "VO";
}

/// <summary>
/// Sales return input checked on the server before save (SD-UC-052, docs/business-rules/SD/sales-return.md). The stock checks of a
/// void (MM-BR-602, MM-BR-356) are made by the inventory service when the RT movements are reversed.
/// </summary>
public static class SalesReturnRules
{
    /// <summary>
    /// The shipment does not exist, is void, is another customer's, or a line is not one of its lines (SD-BR-551). Arg: shipment id.
    /// </summary>
    public const string ShipmentCode = "SD-E-551";

    /// <summary>
    /// A line that is not a stock item, a qty not above 0 or above the returnable qty, or a shipment line twice (SD-BR-553). Args:
    /// line, returnable qty.
    /// </summary>
    public const string QtyCode = "SD-E-553";

    /// <summary>The return date is before the shipment date (SD-BR-554). Arg: shipment date.</summary>
    public const string DateCode = "SD-E-554";

    /// <summary>A Credit Memo a sales return made is changed or deleted on the Credit Memo screen (SD-BR-558). Arg: Credit Memo number.</summary>
    public const string MemoLockedCode = "SD-E-558";

    /// <summary>The return is void, or its Credit Memo is applied, so it cannot be voided (SD-BR-559). Arg: return number.</summary>
    public const string VoidCode = "SD-E-559";

    /// <summary>A shipment with returns that are not void is voided or changed (SD-BR-561). Arg: shipment number.</summary>
    public const string ShipmentReturnedCode = "SD-E-561";

    /// <summary>A required field is empty. Arg: field name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>
    /// Decimals of the cost and the Credit Memo price a return works out. It was the most a unit price could have (6) before
    /// BC-BR-422 narrowed the setting range to the data dictionary UnitPrice scale 4; it stays 6 until a business rule sets it.
    /// </summary>
    public const int PriceDecimals = 6;

    /// <summary>
    /// SD-BR-551, SD-BR-553~556, MM-BR-359: checks the return against its locked shipment and makes the lines to save, numbered from
    /// 1 in the order given. A line comes back at the cost of its own issue; a Kit line brings each component back at the cost it
    /// left at (MM-BR-007).
    /// </summary>
    /// <param name="customerId">The customer the request names, or null to take the shipment's.</param>
    /// <param name="shipmentLines">The shipment's lines by id.</param>
    /// <param name="issues">The shipment's issue movements still in force, by line seq.</param>
    /// <exception cref="DomainException">
    /// SD-E-551, 553, 554; MM-E-355 a stock line without an issue to take its cost and lot from; Common-E-005 without lines; BC-E-423
    /// a qty with too many decimals.
    /// </exception>
    public static IReadOnlyList<SalesReturnLine> Check(
        ReturnShipment shipment, long? customerId, DateOnly returnDt, IReadOnlyList<SalesReturnLineInput> lines,
        IReadOnlyDictionary<long, ReturnShipmentLine> shipmentLines, ILookup<int, ShipmentIssue> issues, IDecimalPolicy decimals)
    {
        // SD-BR-551: one shipment of the customer that is not void
        if (shipment.Status == ShipmentStatus.Void || (customerId is { } c && c != shipment.CustomerId))
        {
            throw new DomainException(ShipmentCode, shipment.Id);
        }
        // SD-BR-554: not before the shipment; a closed month is refused when the RT movement is posted (MM-BR-004)
        if (returnDt < shipment.ShipDt)
        {
            throw new DomainException(DateCode, shipment.ShipDt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        }
        if (lines.Count == 0)
        {
            throw new DomainException(RequiredCode, "lines");
        }

        var seen = new HashSet<long>();
        var result = new List<SalesReturnLine>(lines.Count);
        foreach (var (input, seq) in lines.Select((l, i) => (l, i + 1)))
        {
            var line = shipmentLines.GetValueOrDefault(input.ShipmentLineId);
            if (line is null || line.ShipmentId != shipment.Id)
            {
                throw new DomainException(ShipmentCode, shipment.Id);
            }
            // SD-BR-553: stock item lines only (SD-BR-112), one line per shipment line, 0 < qty ≤ returnable qty
            if (line.ItemType is null or ItemStock.Service || !seen.Add(line.Id)
                || input.ReturnQty <= 0 || input.ReturnQty > line.ReturnableQty)
            {
                throw new DomainException(QtyCode, seq, Math.Max(0m, line.ReturnableQty));
            }
            decimals.EnsureQty(DecimalModule.Sd, input.ReturnQty, "returnQty");

            var warehouseId = input.WarehouseId ?? line.WarehouseId;
            // Another warehouse has its own Locations: the stock comes back to its Location '*' there (MM-BR-359, MM-BR-713)
            long? locationId = warehouseId == line.WarehouseId ? line.LocationId : null;
            var mine = issues[line.Seq].ToList();
            IReadOnlyList<ReturnReceipt> receipts = line.ItemType == ItemStock.Kit
                ? KitReceipts(seq, line, mine, warehouseId, input.ReturnQty)
                : [OwnReceipt(seq, line, mine, warehouseId, locationId, input)];
            var unbilled = UnbilledPart(input.ReturnQty, line.UnbilledQty);
            result.Add(new SalesReturnLine(
                seq, line.Id, line.ItemId, warehouseId, locationId, line.LotId, input.ReturnQty, unbilled, input.ReturnQty - unbilled,
                CostOf(receipts, input.ReturnQty), receipts));
        }
        return result;
    }

    /// <summary>SD-BR-556: the qty left to bill is taken first, the rest is the Credit qty.</summary>
    public static decimal UnbilledPart(decimal returnQty, decimal unbilledQty) => Math.Min(returnQty, Math.Max(0m, unbilledQty));

    /// <summary>
    /// SD-BR-557, also the Kit components of SD-BR-555: takes qty from sources in their order. The qty earlier returns already took
    /// (skip) comes off the first sources, so each source gives at most its own qty.
    /// </summary>
    /// <returns>The source and the qty taken from it; empty when nothing is taken.</returns>
    /// <exception cref="DomainException">SD-E-553 (line, qty that could be taken) when the sources do not cover the qty (data out of step).</exception>
    public static IReadOnlyList<(T Source, decimal Qty)> Allocate<T>(
        int seq, IReadOnlyList<T> sources, Func<T, decimal> qtyOf, decimal skip, decimal qty)
    {
        var picks = new List<(T, decimal)>();
        var left = qty;
        skip = Math.Max(0m, skip);
        foreach (var source in sources)
        {
            if (left <= 0)
            {
                break;
            }
            var available = qtyOf(source);
            var skipped = Math.Min(skip, available);
            skip -= skipped;
            available -= skipped;
            if (available <= 0)
            {
                continue;
            }
            var take = Math.Min(available, left);
            picks.Add((source, take));
            left -= take;
        }
        return left > 0 ? throw new DomainException(QtyCode, seq, qty - left) : picks;
    }

    /// <summary>
    /// SD-BR-557: the invoice lines a Credit qty gives back, newest first. The qty earlier returns already credited is taken from the
    /// newest lines first.
    /// </summary>
    public static IReadOnlyList<CreditPick> AllocateCredit(int seq, IReadOnlyList<CreditSource> sources, decimal alreadyCredited, decimal creditQty) =>
        [.. Allocate(seq, sources, s => s.Qty, alreadyCredited, creditQty).Select(p => new CreditPick(p.Source, p.Qty))];

    /// <summary>
    /// SD-BR-557: the price a Credit Memo line takes back, the source invoice line's price after its discount (SD-BR-005: the rate
    /// is a negative percentage), to <see cref="PriceDecimals"/> decimals.
    /// </summary>
    public static decimal NetPrice(decimal prc, decimal dcRate) =>
        Math.Round(prc * (1m + dcRate / 100m), PriceDecimals, MidpointRounding.AwayFromZero);

    /// <summary>SD-BR-559: only a saved return whose Credit Memo is not applied can be voided.</summary>
    /// <exception cref="DomainException">SD-E-559 when the return is already void.</exception>
    /// <returns>False when the Credit Memo is applied (the caller answers 409 SD-E-559).</returns>
    public static bool CanVoid(string status, string returnNo, decimal? memoTotDnAmt, decimal? memoBalAmt)
    {
        if (status == SalesReturnStatus.Void)
        {
            throw new DomainException(VoidCode, returnNo);
        }
        return memoTotDnAmt == memoBalAmt;
    }

    /// <summary>SD-BR-561: a shipment with returns that are not void is not voided or changed; void the returns first.</summary>
    /// <exception cref="DomainException">SD-E-561 with the shipment number.</exception>
    public static void EnsureNotReturned(string shipNo, bool hasOpenReturn)
    {
        if (hasOpenReturn)
        {
            throw new DomainException(ShipmentReturnedCode, shipNo);
        }
    }

    /// <summary>SD-BR-558: a Credit Memo a sales return made is changed or deleted only by voiding the return.</summary>
    /// <exception cref="DomainException">SD-E-558 with the Credit Memo number.</exception>
    public static void EnsureMemoEditable(string dnNo, long? salesReturnId)
    {
        if (salesReturnId is not null)
        {
            throw new DomainException(MemoLockedCode, dnNo);
        }
    }

    // SD-BR-555, MM-BR-359: the line's own item at the price of its issue, into the line's lot (or the lot the user names)
    private static ReturnReceipt OwnReceipt(
        int seq, ReturnShipmentLine line, IReadOnlyList<ShipmentIssue> issues, long warehouseId, long? locationId, SalesReturnLineInput input)
    {
        var issue = issues.LastOrDefault(i => i.SetItemId is null && i.ItemId == line.ItemId)
            ?? throw new DomainException(LotRules.RequiredCode, seq);
        var lotNo = string.IsNullOrWhiteSpace(input.LotNo) ? null : input.LotNo.Trim().ToUpperInvariant();
        return lotNo is null || lotNo == line.LotNo
            ? new ReturnReceipt(seq, line.ItemId, null, warehouseId, locationId, line.LotId, null, input.ReturnQty, issue.Prc)
            : new ReturnReceipt(seq, line.ItemId, null, warehouseId, locationId, null, lotNo, input.ReturnQty, issue.Prc);
    }

    // SD-BR-555, MM-BR-007: each component comes back at the cost and lot it left at. A component's qty per Kit is what the line
    // issued over its shipped qty; the qty earlier returns took comes off its first issues
    private static List<ReturnReceipt> KitReceipts(
        int seq, ReturnShipmentLine line, IReadOnlyList<ShipmentIssue> issues, long warehouseId, decimal returnQty)
    {
        var receipts = new List<ReturnReceipt>();
        foreach (var component in issues.Where(i => i.SetItemId == line.ItemId).GroupBy(i => i.ItemId))
        {
            var perKit = component.Sum(i => i.Qty) / line.ShipQty;
            foreach (var (issue, qty) in Allocate(seq, [.. component.OrderBy(i => i.Id)], i => i.Qty, perKit * line.ReturnedQty, perKit * returnQty))
            {
                receipts.Add(new ReturnReceipt(
                    seq, issue.ItemId, line.ItemId, warehouseId, warehouseId == line.WarehouseId ? issue.LocationId : null, issue.LotId, null,
                    qty, issue.Prc));
            }
        }
        return receipts;
    }

    // The cost of one unit of the line: what its receipts bring back over its qty
    private static decimal CostOf(IReadOnlyList<ReturnReceipt> receipts, decimal returnQty) =>
        Math.Round(receipts.Sum(r => r.Qty * r.Prc) / returnQty, PriceDecimals, MidpointRounding.AwayFromZero);
}
