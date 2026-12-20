using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.SetItems;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.Labels;
using QuroErp.Domain.Mm.Lots;
using QuroErp.Domain.Mm.PurchaseOrders;
using QuroErp.Validation;
using FieldRules = QuroErp.Validation.DocumentRules;

namespace QuroErp.Domain.Mm.GoodsReceipts;

/// <summary>
/// Header fields of a goods receipt. WarehouseId is the line default (MM-BR-703); the rate is the document currency's value in
/// base currency (BC-BR-412). TaxIncluded: prices and line amounts include VAT (BC-BR-549, BC-BR-544). GrDt is empty only on a
/// draft, which has no stock movement yet (BC-BR-604).
/// </summary>
public sealed record GoodsReceiptHeader(
    long VendorId, DateOnly? GrDt, long WarehouseId, string? RefNo, string? Remarks, string CurrencyCode, decimal ExchangeRate,
    bool TaxIncluded = false);

/// <summary>
/// A line the user enters, with the header warehouse and vendor tax code already applied as defaults. LocationId null is
/// Location '*' (MM-BR-713). The user does not name the Lot: a lot-managed item gets a new one with these attributes (MM-BR-353,
/// MM-BR-364). PalletQty null makes no Pallet (MM-BR-910).
/// </summary>
public sealed record GoodsReceiptLineInput(
    long ItemId, string? ItemName, long? WarehouseId, decimal GrQty, decimal GrPrc, long TaxCodeId, bool Deductible,
    long? PurchaseOrderLineId, long? LocationId = null, decimal? PalletQty = null, LotAttributes? Lot = null);

/// <summary>
/// A saved line. Saved lines never change (MM-BR-107) except their Lot attributes (MM-BR-364); InvoicedQty and ReturnedQty lock
/// the receipt (MM-BR-104). Lot is the attributes to keep: the saved ones, or the ones a save asks for.
/// </summary>
public sealed record StoredGoodsReceiptLine(
    long Id, int Seq, long ItemId, string? ItemName, long WarehouseId, long? LotId, decimal GrQty, decimal GrPrc, long TaxCodeId,
    bool Deductible, long? PurchaseOrderLineId, decimal InvoicedQty, decimal ReturnedQty, long? LocationId = null,
    decimal? PalletQty = null, LotAttributes? Lot = null);

/// <summary>
/// A line with the amounts the server computed: GrAmt = round(qty × price) (MM-BR-112), supply and tax (MM-BR-162) and, for new
/// lines, the stock amount in base currency (MM-BR-164). Id is null for a new line. Lot is the checked Lot attributes (MM-BR-364).
/// </summary>
public sealed record GoodsReceiptLine(
    long? Id, int Seq, long ItemId, string? ItemName, long WarehouseId, long? LotId, decimal GrQty, decimal GrPrc, decimal GrAmt,
    long TaxCodeId, decimal SupplyAmt, decimal TaxAmt, bool Deductible, long? PurchaseOrderLineId, decimal StockAmt,
    long? LocationId = null, decimal? PalletQty = null, LotAttributes? Lot = null)
{
    /// <summary>Unit cost in base currency for the GR stock movement: stock amount / qty (MM-BR-111, MM-BR-164).</summary>
    public decimal StockPrice => StockAmt / GrQty;
}

/// <summary>Header totals: supply, tax, total = supply + tax (MM-BR-112) and the total in base currency (BC-BR-413).</summary>
public sealed record GoodsReceiptTotals(decimal SupplyAmt, decimal TaxAmt, decimal TotGrAmt, decimal TotBaseAmt);

/// <summary>A tax code's rate on the receipt date and its kind, which decides whether the tax goes into cost (MM-BR-164).</summary>
public sealed record ReceiptTaxCode(TaxCodeRate Rate, string Kind);

/// <summary>
/// A purchase order line a receipt line can come from, read while its order is locked. ReceivedQty is what every saved receipt
/// line has received (mm_purchase_order_line.receipt_qty, MM-BR-108). TaxIncluded is the order's VAT included flag (BC-BR-550).
/// </summary>
public sealed record ReceiptPoLine(
    long Id, long PurchaseOrderId, string PoNo, int PoSeq, string Status, long VendorId, string CurrencyCode, decimal ExchangeRate,
    decimal PoQty, decimal ReceivedQty, bool TaxIncluded = false);

/// <summary>
/// What the rules need from masters: item types, usable warehouses, tax codes, the PO lines the new lines name and the
/// lot-managed items among the lines (MM-BR-364).
/// </summary>
public sealed record GoodsReceiptMasters(
    IReadOnlyDictionary<long, string> ItemTypes, IReadOnlySet<long> UsableWarehouses, IReadOnlyDictionary<long, ReceiptTaxCode> TaxCodes,
    IReadOnlyDictionary<long, ReceiptPoLine> PoLines, IReadOnlySet<long>? LotManagedItems = null);

/// <summary>Company settings for amounts: base currency, tax unit (BC-BR-543) and the MM rounding mode (BC-BR-424).</summary>
public sealed record GoodsReceiptSettings(string BaseCurrencyCode, string TaxCalcMode, RoundingMode RoundingMode = RoundingMode.HalfUp);

/// <summary>A new line that receives more than its PO line has left (MM-BR-102).</summary>
public sealed record OverReceipt(string PoNo, int Seq, decimal RemainingQty);

/// <summary>Values of the over-receipt mode (mm_inventory_setting.over_receipt_mode, MM-BR-102). No row means DENY.</summary>
public static class OverReceiptModes
{
    public const string Deny = "DENY";
    public const string Warn = "WARN";

    public static IReadOnlyList<string> All { get; } = [Deny, Warn];

    public static string OrDefault(string? mode) => mode == Warn ? Warn : Deny;
}

/// <summary>Goods receipt status: the invoice matching status computed from quantities (MM-BR-105).</summary>
public static class GoodsReceiptStatus
{
    /// <summary>Nothing invoiced.</summary>
    public const string Open = "OP";

    /// <summary>Some quantity invoiced.</summary>
    public const string PartiallyInvoiced = "PA";

    /// <summary>Every line fully invoiced (uninvoiced qty 0).</summary>
    public const string Closed = "CL";

    /// <summary>Total 0.</summary>
    public const string Void = "VO";
}

/// <summary>
/// Goods receipt input checked on the server before save (MM-UC-004, docs/business-rules/MM/goods-receipt.md). Tax comes from
/// TaxCalculator; stock movements are posted by the inventory service.
/// </summary>
public static class GoodsReceiptRules
{
    public const string QtyCode = "MM-E-101";

    /// <summary>More than the PO line has left in DENY mode (MM-BR-102). Args: PO number, line, remaining qty.</summary>
    public const string OverReceiptCode = "MM-E-102";

    /// <summary>More than the PO line has left in WARN mode (MM-BR-102). Args: PO number, line, remaining qty.</summary>
    public const string OverReceiptWarningCode = "MM-W-102";

    /// <summary>Request field that answers <see cref="OverReceiptWarningCode"/> (api.md "경고").</summary>
    public const string ConfirmOverReceiptField = "confirmOverReceipt";

    public const string PriceCode = "MM-E-103";

    /// <summary>A line is invoiced or returned (MM-BR-104, MM-BR-790). Arg: GR number.</summary>
    public const string LockedCode = "MM-E-104";

    /// <summary>A saved line was changed (MM-BR-107). Arg: line.</summary>
    public const string LineChangedCode = "MM-E-107";

    /// <summary>The item is missing or not Inventory or Service (MM-BR-115). Arg: line.</summary>
    public const string ItemCode = "MM-E-115";

    /// <summary>The vendor of a saved receipt changed (MM-BR-116).</summary>
    public const string VendorChangedCode = "MM-E-116";

    /// <summary>The date of a receipt with lines changed (MM-BR-117).</summary>
    public const string DateChangedCode = "MM-E-117";

    /// <summary>The currency or rate differs from the PO, or the currency of a receipt with lines changed (MM-BR-161). Args: currency, rate.</summary>
    public const string CurrencyCode = "MM-E-161";

    /// <summary>A line comes from a PO that is not PO/RE or belongs to another vendor (MM-BR-024, MM-BR-113). Arg: PO number.</summary>
    public const string PoNotReceivableCode = "MM-E-024";

    /// <summary>A line has no warehouse (MM-BR-703). Arg: line.</summary>
    public const string WarehouseCode = "MM-E-703";

    /// <summary>A vendor, warehouse, tax code or PO line does not exist or is not in use. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    /// <summary>A required field is empty. Arg: field name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>Item types a receipt can take (MM-BR-115). Assets are Enterprise.</summary>
    public static IReadOnlyList<string> ReceivableItemTypes { get; } = [StockItemType, "SERVICE"];

    /// <summary>The item type of the receipt with stock, so with a Location, Lot and Pallets (MM-BR-008, MM-BR-910).</summary>
    public const string StockItemType = "INVENTORY";

    /// <summary>MM-BR-104, MM-BR-790: no line matched by a supplier invoice and no vendor return.</summary>
    /// <exception cref="DomainException">MM-E-104.</exception>
    public static void EnsureEditable(string grNo, IEnumerable<StoredGoodsReceiptLine> lines)
    {
        if (IsLocked(lines))
        {
            throw new DomainException(LockedCode, grNo);
        }
    }

    /// <summary>MM-BR-104, MM-BR-790: a line is matched by a supplier invoice or returned.</summary>
    public static bool IsLocked(IEnumerable<StoredGoodsReceiptLine> lines) => lines.Any(l => l.InvoicedQty != 0 || l.ReturnedQty != 0);

    /// <summary>
    /// MM-BR-104 with MM-BR-364: a locked receipt takes only Lot attribute changes, so the header stays, every saved line comes
    /// back unchanged and nothing is added.
    /// </summary>
    /// <param name="lines">The lines of the save: the saved line id (null for a new line) and the line.</param>
    /// <exception cref="DomainException">MM-E-104.</exception>
    public static void EnsureLotAttributesOnly(
        string grNo, GoodsReceiptHeader stored, GoodsReceiptHeader header, IReadOnlyList<StoredGoodsReceiptLine> storedLines,
        IReadOnlyList<(long? Id, GoodsReceiptLineInput Line)> lines)
    {
        var byId = storedLines.ToDictionary(l => l.Id);
        if (header != stored || lines.Count != storedLines.Count
            || lines.Any(l => l.Id is not { } id || !byId.TryGetValue(id, out var saved) || IsChanged(saved, l.Line))
            || lines.Select(l => l.Id).Distinct().Count() != lines.Count)
        {
            throw new DomainException(LockedCode, grNo);
        }
    }

    /// <summary>
    /// MM-BR-116: the vendor is fixed after the first save. MM-BR-117: no date change while lines are saved, except on a draft,
    /// whose lines have no stock on that date yet (BC-BR-604). MM-BR-161: no currency change while lines are saved.
    /// </summary>
    /// <exception cref="DomainException">MM-E-116, MM-E-117, MM-E-161.</exception>
    public static void EnsureHeaderChange(GoodsReceiptHeader stored, int storedLineCount, GoodsReceiptHeader header, bool draft = false)
    {
        if (header.VendorId != stored.VendorId)
        {
            throw new DomainException(VendorChangedCode);
        }
        if (!draft && storedLineCount > 0 && header.GrDt != stored.GrDt)
        {
            throw new DomainException(DateChangedCode);
        }
        if (storedLineCount > 0 && (header.CurrencyCode != stored.CurrencyCode || header.ExchangeRate != stored.ExchangeRate))
        {
            throw new DomainException(CurrencyCode, header.CurrencyCode, header.ExchangeRate);
        }
    }

    /// <summary>
    /// MM-BR-107: a saved line comes back as it was; to change it, delete it and add a new one. Its Lot attributes may change
    /// (MM-BR-364). A missing warehouse or Location keeps the saved one.
    /// </summary>
    /// <exception cref="DomainException">MM-E-107.</exception>
    public static void EnsureUnchanged(StoredGoodsReceiptLine stored, GoodsReceiptLineInput line)
    {
        if (IsChanged(stored, line))
        {
            throw new DomainException(LineChangedCode, stored.Seq);
        }
    }

    private static bool IsChanged(StoredGoodsReceiptLine stored, GoodsReceiptLineInput line) =>
        line.ItemId != stored.ItemId || line.GrQty != stored.GrQty || line.GrPrc != stored.GrPrc
        || (line.WarehouseId ?? stored.WarehouseId) != stored.WarehouseId || line.TaxCodeId != stored.TaxCodeId
        || line.Deductible != stored.Deductible || line.PurchaseOrderLineId != stored.PurchaseOrderLineId
        || (line.LocationId is { } locationId && locationId != stored.LocationId) || line.PalletQty != stored.PalletQty;

    /// <summary>
    /// MM-BR-161: the currency and rate of a receipt with PO lines are the PO's; without PO lines the requested ones (the vendor's
    /// currency and the date's rate by default). All PO lines must share one currency and rate.
    /// </summary>
    /// <exception cref="DomainException">MM-E-161 when the request or another PO line disagrees.</exception>
    public static (string CurrencyCode, decimal ExchangeRate) DocumentCurrency(
        string? requestedCurrency, decimal? requestedRate, IEnumerable<ReceiptPoLine> poLines)
    {
        var pairs = poLines.Select(p => (p.CurrencyCode, p.ExchangeRate)).Distinct().ToList();
        if (pairs.Count == 0)
        {
            return (requestedCurrency ?? "", requestedRate ?? 0m);
        }
        var (currency, rate) = pairs[0];
        if (pairs.Count > 1 || (requestedCurrency is not null && requestedCurrency != currency)
            || (requestedRate is not null && requestedRate != rate))
        {
            throw new DomainException(CurrencyCode, requestedCurrency ?? currency, requestedRate ?? rate);
        }
        return (currency, rate);
    }

    /// <summary>
    /// Checks the header and the new lines and computes every line's amounts. Saved lines keep their values and are not checked
    /// again; new lines are numbered from nextSeq in the order given. Tax is computed over the whole document (BC-BR-543).
    /// </summary>
    /// <param name="storedWarehouseId">The saved header warehouse, which may stay after it is set not in use (MM-BR-704).</param>
    /// <param name="draft">A draft (BC-BR-604): quantity and price above zero are checked when it is confirmed.</param>
    /// <exception cref="DomainException">
    /// MM-E-101, 103, 115, 364, 703, 910, MM-E-024, MM-E-161; Common-E-005, Common-E-006; BC-E-412 for an unknown currency;
    /// BC-E-423 for a rate with more than 10 decimals.
    /// </exception>
    public static (IReadOnlyList<GoodsReceiptLine> Lines, GoodsReceiptTotals Totals) Calculate(
        GoodsReceiptHeader header, IReadOnlyList<StoredGoodsReceiptLine> kept, IReadOnlyList<GoodsReceiptLineInput> added, int nextSeq,
        GoodsReceiptMasters masters, GoodsReceiptSettings settings, IAmountRounder rounder, long? storedWarehouseId = null, bool draft = false)
    {
        // BC-BR-681: lengths and decimals of the shared rule set on the header and the new lines (saved lines were checked)
        FieldErrorsException.Check(FieldRules.GoodsReceiptRules.Set, FieldValues.Of(header), FieldRuleRows.After(kept.Count, added));
        CheckHeader(header, storedWarehouseId, masters, settings, rounder);
        var lines = new List<GoodsReceiptLine>(kept.Count + added.Count);
        lines.AddRange(kept.Select(l => new GoodsReceiptLine(
            l.Id, l.Seq, l.ItemId, l.ItemName, l.WarehouseId, l.LotId, l.GrQty, l.GrPrc, 0m, l.TaxCodeId, 0m, 0m, l.Deductible,
            l.PurchaseOrderLineId, 0m, l.LocationId, l.PalletQty, LotAttributesOf(l.Seq, l.ItemId, l.Lot, masters))));
        foreach (var (line, seq) in added.Select((l, i) => (l, nextSeq + i)))
        {
            CheckLine(line, seq, header, masters, draft);
            lines.Add(new GoodsReceiptLine(
                null, seq, line.ItemId, line.ItemName, line.WarehouseId!.Value, null, line.GrQty, line.GrPrc, 0m, line.TaxCodeId, 0m, 0m,
                line.Deductible, line.PurchaseOrderLineId, 0m, line.LocationId, line.PalletQty,
                LotAttributesOf(seq, line.ItemId, line.Lot, masters)));
        }

        foreach (var taxCodeId in kept.Select(l => l.TaxCodeId).Where(id => !masters.TaxCodes.ContainsKey(id)))
        {
            throw new DomainException(NotFoundCode, taxCodeId);
        }
        // MM-BR-112: supply = round(qty × price); MM-BR-162: tax with the receipt date rates
        lines = [.. lines.Select(l => l with { GrAmt = Rounding.Round(l.GrQty * l.GrPrc, rounder.DecimalsOf(header.CurrencyCode), settings.RoundingMode) })];
        var tax = new TaxCalculator(rounder).Calculate(
            [.. lines.Select(l => new TaxLineInput(l.TaxCodeId, l.GrAmt))], masters.TaxCodes.ToDictionary(t => t.Key, t => t.Value.Rate),
            settings.TaxCalcMode, header.CurrencyCode, settings.RoundingMode, header.TaxIncluded);
        lines = [.. lines.Select((l, i) => l with
        {
            SupplyAmt = tax.Lines[i].SupplyAmt,
            TaxAmt = tax.Lines[i].TaxAmt,
            StockAmt = l.Id is null
                ? StockAmount(tax.Lines[i].SupplyAmt, tax.Lines[i].TaxAmt, masters.TaxCodes[l.TaxCodeId].Kind, l.Deductible, header, settings, rounder)
                : 0m,
        })];
        var totals = new GoodsReceiptTotals(
            tax.SupplyAmt, tax.TaxAmt, tax.TotalAmt,
            ExchangeRate.BaseAmount(tax.TotalAmt, header.ExchangeRate, settings.BaseCurrencyCode, rounder, settings.RoundingMode));
        return (lines, totals);
    }

    /// <summary>
    /// MM-BR-164: stock amount in base currency = supply + the tax that goes into cost (US sales tax, KR non-deductible VAT),
    /// converted with the document rate. KR deductible VAT stays out of cost.
    /// </summary>
    public static decimal StockAmount(
        decimal supplyAmt, decimal taxAmt, string taxKind, bool deductible, GoodsReceiptHeader header, GoodsReceiptSettings settings,
        IAmountRounder rounder) =>
        StockAmount(supplyAmt, taxAmt, taxKind, deductible, header.ExchangeRate, settings.BaseCurrencyCode, rounder, settings.RoundingMode);

    /// <summary>MM-BR-164 with the document rate given: the supplier invoice uses it for its lines and the receipt lines (MM-BR-758).</summary>
    public static decimal StockAmount(
        decimal supplyAmt, decimal taxAmt, string taxKind, bool deductible, decimal exchangeRate, string baseCurrencyCode,
        IAmountRounder rounder, RoundingMode roundingMode)
    {
        var costTax = taxKind == TaxKind.SalesTax || (IsVat(taxKind) && !deductible) ? taxAmt : 0m;
        return ExchangeRate.BaseAmount(supplyAmt + costTax, exchangeRate, baseCurrencyCode, rounder, roundingMode);
    }

    /// <summary>
    /// MM-BR-102: new lines that, together, receive more than their PO line has left (PO qty − what saved receipt lines received).
    /// One entry per PO line, at its first new line. Lines without a PO are not checked (MM-BR-114).
    /// </summary>
    public static IReadOnlyList<OverReceipt> OverReceipts(IReadOnlyList<GoodsReceiptLine> lines, IReadOnlyDictionary<long, ReceiptPoLine> poLines) =>
        [.. lines.Where(l => l.Id is null && l.PurchaseOrderLineId is not null)
            .GroupBy(l => l.PurchaseOrderLineId!.Value)
            .Select(g => (Po: poLines[g.Key], First: g.First(), Qty: g.Sum(l => l.GrQty)))
            .Where(x => x.Qty > x.Po.PoQty - x.Po.ReceivedQty)
            .Select(x => new OverReceipt(x.Po.PoNo, x.First.Seq, x.Po.PoQty - x.Po.ReceivedQty))];

    /// <summary>
    /// MM-BR-105: total 0 → VO, nothing invoiced → OP, every line's uninvoiced qty (receipt − returned − invoiced, MM-BR-753) 0
    /// → CL, else PA.
    /// </summary>
    public static string StatusOf(decimal totGrAmt, IReadOnlyCollection<(decimal GrQty, decimal InvoicedQty, decimal ReturnedQty)> lines) =>
        StatusOf(totGrAmt, lines.Any(l => l.InvoicedQty != 0), lines.All(l => l.GrQty - l.ReturnedQty - l.InvoicedQty == 0));

    /// <summary>MM-BR-105 from flags the list query computes: any line invoiced, every line's uninvoiced qty 0.</summary>
    public static string StatusOf(decimal totGrAmt, bool anyInvoiced, bool allInvoiced)
    {
        if (totGrAmt == 0)
        {
            return GoodsReceiptStatus.Void;
        }
        if (!anyInvoiced)
        {
            return GoodsReceiptStatus.Open;
        }
        return allInvoiced ? GoodsReceiptStatus.Closed : GoodsReceiptStatus.PartiallyInvoiced;
    }

    /// <summary>
    /// MM-BR-920, MM-BR-923: a PO number scanned on the PDA must be an order of this system that can still be received
    /// (MM-BR-024, MM-BR-113). A null status counts as approved, as in the PC import. vendorId, when given, must be the order's vendor.
    /// </summary>
    /// <param name="found">False when no order has this number.</param>
    /// <exception cref="DomainException">MM-E-923 for an unknown PO number; MM-E-024 for an order that cannot be received.</exception>
    public static void EnsurePdaPo(string poNo, bool found, string? status, long? orderVendorId, long? vendorId)
    {
        if (!found)
        {
            throw new DomainException(LabelCode.UnknownCode, poNo);
        }
        if ((status ?? PoStatusCode.Approved) is not (PoStatusCode.Approved or PoStatusCode.PartiallyReceived)
            || (vendorId is not null && orderVendorId != vendorId))
        {
            throw new DomainException(PoNotReceivableCode, poNo);
        }
    }

    /// <summary>MM-BR-920, MM-BR-923: an item scanned on the PDA must have a line with remaining qty on the scanned PO.</summary>
    /// <param name="itemCd">The item's code for the message; null when no item has this id.</param>
    /// <exception cref="DomainException">MM-E-923 with the item code, or the id when the item is unknown.</exception>
    public static void EnsureItemOnPo(long itemId, string? itemCd, IEnumerable<long> openLineItemIds)
    {
        if (!openLineItemIds.Contains(itemId))
        {
            throw new DomainException(LabelCode.UnknownCode, itemCd ?? itemId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    /// <summary>MM-BR-364: the checked Lot attributes of a line; only a lot-managed item has any.</summary>
    private static LotAttributes LotAttributesOf(int seq, long itemId, LotAttributes? lot, GoodsReceiptMasters masters) =>
        lot is null
            ? LotAttributes.None
            : LotRules.CheckAttributes(seq, masters.LotManagedItems?.Contains(itemId) == true, lot.SupplierLotNo, lot.MfgDt, lot.ExpiryDt);

    private static bool IsVat(string kind) => kind is TaxKind.VatStandard or TaxKind.VatZero or TaxKind.VatExempt;

    private static void CheckHeader(
        GoodsReceiptHeader header, long? storedWarehouseId, GoodsReceiptMasters masters, GoodsReceiptSettings settings, IAmountRounder rounder)
    {
        if (header.VendorId <= 0)
        {
            throw new DomainException(RequiredCode, nameof(GoodsReceiptHeader.VendorId));
        }
        rounder.DecimalsOf(header.CurrencyCode);
        // BC-BR-412: rate above zero and 1 for the base currency
        if (header.ExchangeRate <= 0 || (header.CurrencyCode == settings.BaseCurrencyCode && header.ExchangeRate != 1m))
        {
            throw new DomainException(CurrencyCode, header.CurrencyCode, header.ExchangeRate);
        }
        ExchangeRate.EnsureDecimals(header.ExchangeRate, "exchangeRate");
        if (header.WarehouseId != storedWarehouseId && !masters.UsableWarehouses.Contains(header.WarehouseId))
        {
            throw new DomainException(NotFoundCode, header.WarehouseId);
        }
    }

    private static void CheckLine(GoodsReceiptLineInput line, int seq, GoodsReceiptHeader header, GoodsReceiptMasters masters, bool draft)
    {
        masters.ItemTypes.TryGetValue(line.ItemId, out var itemType);
        SetItemRules.EnsureNotReceived(itemType, seq);
        if (itemType is null || !ReceivableItemTypes.Contains(itemType))
        {
            throw new DomainException(ItemCode, seq);
        }
        if (!draft && line.GrQty <= 0)
        {
            throw new DomainException(QtyCode, seq);
        }
        if (!draft && line.GrPrc == 0)
        {
            throw new DomainException(PriceCode, seq);
        }
        // MM-BR-910: Pallets hold stock, so a Service line has none
        PalletRules.EnsurePalletQty(seq, line.PalletQty, itemType == StockItemType);
        // MM-BR-703: the line warehouse, the header's by default; MM-BR-704: only warehouses in use for new lines
        if (line.WarehouseId is not { } warehouseId)
        {
            throw new DomainException(WarehouseCode, seq);
        }
        if (!masters.UsableWarehouses.Contains(warehouseId))
        {
            throw new DomainException(NotFoundCode, warehouseId);
        }
        if (!masters.TaxCodes.ContainsKey(line.TaxCodeId))
        {
            throw new DomainException(RequiredCode, nameof(GoodsReceiptLineInput.TaxCodeId));
        }
        if (line.PurchaseOrderLineId is { } poLineId)
        {
            var po = masters.PoLines.GetValueOrDefault(poLineId) ?? throw new DomainException(NotFoundCode, poLineId);
            // MM-BR-024, MM-BR-113: only approved or partly received orders of the same vendor
            if (po.Status is not (PoStatusCode.Approved or PoStatusCode.PartiallyReceived) || po.VendorId != header.VendorId)
            {
                throw new DomainException(PoNotReceivableCode, po.PoNo);
            }
        }
    }
}
