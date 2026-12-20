using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.GoodsReceipts;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.Lots;
using QuroErp.Domain.Mm.SupplierInvoices;

namespace QuroErp.Domain.Mm.VendorReturns;

/// <summary>The goods receipt a vendor return takes its lines from, read while it is locked (MM-BR-781, MM-BR-784).</summary>
public sealed record ReturnGoodsReceipt(
    long Id, string GrNo, long? VendorId, DateOnly? GrDt, long BusinessPlaceId, string ConfirmStatus = DocumentConfirmStatus.Confirmed);

/// <summary>
/// A goods receipt line as a vendor return reads it while its receipt is locked. ReturnedQty and InvoicedQty are the line's
/// running totals (MM-BR-753, MM-BR-786); CostPrc is the price of its GR movement, null when it has none (MM-BR-785). LotNo is
/// the receipt line's lot, '*' or null without one.
/// </summary>
public sealed record ReturnReceiptLine(
    long Id, long GoodsReceiptId, int Seq, long ItemId, string ItemCd, string? ItemType, bool LotManaged, long WarehouseId,
    long LocationId, long? LotId, string? LotNo, decimal GrQty, decimal ReturnedQty, decimal InvoicedQty, decimal? CostPrc)
{
    /// <summary>MM-BR-783: receipt qty − qty of the returns that are not void.</summary>
    public decimal ReturnableQty => GrQty - ReturnedQty;

    /// <summary>MM-BR-753: receipt qty − returned qty − net invoiced qty.</summary>
    public decimal UninvoicedQty => GrQty - ReturnedQty - InvoicedQty;
}

/// <summary>A line the user enters: the receipt line, the warehouse it leaves (null = the receipt line's) and the qty (MM-BR-783).</summary>
public sealed record VendorReturnLineInput(long GoodsReceiptLineId, long? WarehouseId, decimal ReturnQty);

/// <summary>
/// A checked return line: it leaves WarehouseId (and LocationId, null for Location '*') with the receipt line's lot at CostPrc
/// (MM-BR-785); DebitQty is the part already matched on supplier invoices (MM-BR-786).
/// </summary>
public sealed record VendorReturnLine(
    int Seq, long GoodsReceiptLineId, long ItemId, long WarehouseId, long? LocationId, long LotId, decimal ReturnQty, decimal DebitQty,
    decimal CostPrc);

/// <summary>
/// A supplier invoice line that matched a receipt line: where a Debit Memo takes its price, tax and rate from (MM-BR-787). The
/// newest invoice comes first.
/// </summary>
public sealed record DebitSource(
    long GoodsReceiptLineId, long SupplierInvoiceId, string InvoiceNo, DateOnly InvoiceDt, string CurrencyCode, decimal ExchangeRate,
    decimal Qty, decimal Prc, long TaxCodeId, bool Deductible, bool TaxIncluded = false);

/// <summary>The part of a return line's Debit qty one source invoice line gives back.</summary>
public sealed record DebitPick(DebitSource Source, decimal Qty);

/// <summary>A Debit Memo to write: its header, lines (negative qty, with the vendor return line seq) and totals (MM-BR-787).</summary>
public sealed record DebitMemo(
    SupplierInvoiceHeader Header, IReadOnlyList<DebitMemoLine> Lines, SupplierInvoiceTotals Totals);

/// <summary>One Debit Memo line: the invoice line it writes and the vendor return line it comes from.</summary>
public sealed record DebitMemoLine(SupplierInvoiceLine Line, int ReturnSeq);

/// <summary>Vendor return status (mm_vendor_return.status, MM-BR-789).</summary>
public static class VendorReturnStatus
{
    /// <summary>Saved.</summary>
    public const string Open = "OP";

    /// <summary>Void.</summary>
    public const string Void = "VO";
}

/// <summary>
/// Vendor return input checked on the server before save (MM-UC-033, docs/business-rules/MM/vendor-return.md). The stock checks
/// (MM-BR-602, MM-BR-356) are made by the inventory service when the VR movements are posted.
/// </summary>
public static class VendorReturnRules
{
    /// <summary>The receipt does not exist, has no vendor, or a line is not one of its lines (MM-BR-781). Arg: receipt id.</summary>
    public const string ReceiptCode = "MM-E-781";

    /// <summary>
    /// A line that is not an inventory item, a qty not above 0 or above the returnable qty, or a receipt line twice (MM-BR-783).
    /// Args: line, returnable qty.
    /// </summary>
    public const string QtyCode = "MM-E-783";

    /// <summary>The return date is before the receipt date (MM-BR-784). Arg: receipt date.</summary>
    public const string DateCode = "MM-E-784";

    /// <summary>The Debit Memo of the return is cleared by a payment, so the return cannot be voided (MM-BR-789). Arg: return number.</summary>
    public const string VoidCode = "MM-E-789";

    /// <summary>A required field is empty. Arg: field name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>Item type a return can take back (MM-BR-008).</summary>
    public const string InventoryItemType = "INVENTORY";

    /// <summary>
    /// Checks the return against its locked receipt and makes the lines to save, numbered from 1 in the order given (MM-BR-781,
    /// MM-BR-783~786).
    /// </summary>
    /// <param name="receiptLines">The receipt's lines by id.</param>
    /// <exception cref="DomainException">
    /// MM-E-781, 783, 784; MM-E-355 a lot-managed receipt line without a lot (MM-BR-785); Common-E-005 without lines; BC-E-423 a
    /// qty with too many decimals.
    /// </exception>
    public static IReadOnlyList<VendorReturnLine> Check(
        ReturnGoodsReceipt receipt, DateOnly returnDt, IReadOnlyList<VendorReturnLineInput> lines,
        IReadOnlyDictionary<long, ReturnReceiptLine> receiptLines, IDecimalPolicy decimals)
    {
        // MM-BR-781: one receipt, with its vendor
        if (receipt.VendorId is null)
        {
            throw new DomainException(ReceiptCode, receipt.Id);
        }
        // MM-BR-784: not before the receipt; a closed month is refused when the VR movement is posted (MM-BR-004)
        if (receipt.GrDt is { } grDt && returnDt < grDt)
        {
            throw new DomainException(DateCode, grDt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        }
        if (lines.Count == 0)
        {
            throw new DomainException(RequiredCode, "lines");
        }

        var seen = new HashSet<long>();
        var result = new List<VendorReturnLine>(lines.Count);
        foreach (var (input, seq) in lines.Select((l, i) => (l, i + 1)))
        {
            var receiptLine = receiptLines.GetValueOrDefault(input.GoodsReceiptLineId);
            if (receiptLine is null || receiptLine.GoodsReceiptId != receipt.Id)
            {
                throw new DomainException(ReceiptCode, receipt.Id);
            }
            // MM-BR-783: inventory item lines only, one line per receipt line, 0 < qty ≤ returnable qty
            if (receiptLine.ItemType != InventoryItemType || !seen.Add(receiptLine.Id)
                || input.ReturnQty <= 0 || input.ReturnQty > receiptLine.ReturnableQty)
            {
                throw new DomainException(QtyCode, seq, Math.Max(0m, receiptLine.ReturnableQty));
            }
            decimals.EnsureQty(DecimalModule.Mm, input.ReturnQty, "returnQty");
            // MM-BR-785: the receipt line's lot, which a lot-managed item must have
            if (receiptLine.LotId is not { } lotId
                || (receiptLine.LotManaged && (receiptLine.LotNo is null || receiptLine.LotNo == StockKeyRules.System)))
            {
                throw new DomainException(LotRules.RequiredCode, seq);
            }
            // Another warehouse has its own Locations: the line leaves its Location '*' there
            var warehouseId = input.WarehouseId ?? receiptLine.WarehouseId;
            long? locationId = warehouseId == receiptLine.WarehouseId ? receiptLine.LocationId : null;
            result.Add(new VendorReturnLine(
                seq, receiptLine.Id, receiptLine.ItemId, warehouseId, locationId, lotId, input.ReturnQty,
                DebitQty(input.ReturnQty, receiptLine.UninvoicedQty), receiptLine.CostPrc ?? 0m));
        }
        return result;
    }

    /// <summary>MM-BR-786: the uninvoiced qty is taken first; the rest is the Debit qty.</summary>
    public static decimal DebitQty(decimal returnQty, decimal uninvoicedQty) => Math.Max(0m, returnQty - Math.Max(0m, uninvoicedQty));

    /// <summary>
    /// MM-BR-787: the invoice lines a Debit qty gives back, newest first. The qty earlier Debit Memos already gave back
    /// (alreadyDebited) is taken from the newest lines first, so each line gives back at most its own qty.
    /// </summary>
    /// <param name="sources">The invoice lines of one receipt line, newest first.</param>
    /// <exception cref="DomainException">MM-E-783 when the invoice lines do not cover the Debit qty (data out of step).</exception>
    public static IReadOnlyList<DebitPick> AllocateDebit(
        int seq, IReadOnlyList<DebitSource> sources, decimal alreadyDebited, decimal debitQty)
    {
        var picks = new List<DebitPick>();
        var skip = Math.Max(0m, alreadyDebited);
        var left = debitQty;
        foreach (var source in sources)
        {
            if (left <= 0)
            {
                break;
            }
            var available = source.Qty;
            var skipped = Math.Min(skip, available);
            skip -= skipped;
            available -= skipped;
            if (available <= 0)
            {
                continue;
            }
            var take = Math.Min(available, left);
            picks.Add(new DebitPick(source, take));
            left -= take;
        }
        return left > 0 ? throw new DomainException(QtyCode, seq, debitQty - left) : picks;
    }

    /// <summary>
    /// MM-BR-787: the Debit Memo of a return: vendor, dates = the return, currency, rate and VAT included = the newest source invoice (the
    /// caller checks that the sources do not mix the flag, BC-BR-556), one line per
    /// pick with qty −pick, the source line's price, tax code and deductible. Tax is computed over the memo as on an invoice
    /// (MM-BR-755) and each line gets the price variance that undoes its share of the source variance (MM-BR-758). Null when no
    /// line has a Debit qty.
    /// </summary>
    /// <param name="picks">The picks of each return line by its seq.</param>
    /// <param name="receiptLines">The receipt lines the picks give back, for the price variance.</param>
    /// <param name="taxCodes">Rate (on the source invoice date) and kind of every tax code the picks use.</param>
    public static DebitMemo? BuildDebitMemo(
        long vendorId, string returnNo, DateOnly returnDt, string? remarks, IReadOnlyList<(int Seq, DebitPick Pick)> picks,
        IReadOnlyDictionary<long, InvoiceReceiptLine> receiptLines, IReadOnlyDictionary<long, ReceiptTaxCode> taxCodes,
        SupplierInvoiceSettings settings, IAmountRounder rounder)
    {
        if (picks.Count == 0)
        {
            return null;
        }
        var newest = picks.Select(p => p.Pick.Source).OrderByDescending(s => s.InvoiceDt).ThenByDescending(s => s.SupplierInvoiceId).First();
        var header = new SupplierInvoiceHeader(
            vendorId, returnNo, returnDt, returnDt, null, newest.CurrencyCode, newest.ExchangeRate, false, remarks, newest.TaxIncluded);
        var amountDecimals = rounder.DecimalsOf(header.CurrencyCode);
        var lines = picks.Select((p, i) => new SupplierInvoiceLine(
            null, i + 1, p.Pick.Source.GoodsReceiptLineId, receiptLines[p.Pick.Source.GoodsReceiptLineId].ItemId, -p.Pick.Qty,
            p.Pick.Source.Prc, p.Pick.Source.TaxCodeId, 0m, 0m, p.Pick.Source.Deductible, 0m)).ToList();
        var tax = new TaxCalculator(rounder).Calculate(
            [.. lines.Select(l => new TaxLineInput(l.TaxCodeId, Rounding.Round(l.Qty * l.Prc, amountDecimals, settings.RoundingMode)))],
            taxCodes.ToDictionary(t => t.Key, t => t.Value.Rate), settings.TaxCalcMode, header.CurrencyCode, settings.RoundingMode,
            header.TaxIncluded);
        lines = [.. lines.Select((l, i) => l with { SupplyAmt = tax.Lines[i].SupplyAmt, TaxAmt = tax.Lines[i].TaxAmt })];
        lines = [.. lines.Select(l => l with
        {
            PvAmt = SupplierInvoiceRules.PriceVariance(
                l, receiptLines[l.GoodsReceiptLineId], taxCodes[l.TaxCodeId].Kind, header, settings, rounder),
        })];
        var totals = new SupplierInvoiceTotals(
            tax.SupplyAmt, tax.TaxAmt, tax.TotalAmt,
            ExchangeRate.BaseAmount(tax.TotalAmt, header.ExchangeRate, settings.BaseCurrencyCode, rounder, settings.RoundingMode));
        return new DebitMemo(header, [.. lines.Select((l, i) => new DebitMemoLine(l, picks[i].Seq))], totals);
    }

    /// <summary>MM-BR-789: only a saved return whose Debit Memo nothing cleared can be voided.</summary>
    /// <exception cref="DomainException">MM-E-789 when the return is already void.</exception>
    /// <returns>False when the Debit Memo is cleared by a payment (the caller answers 409 MM-E-789).</returns>
    public static bool CanVoid(string status, string returnNo, decimal? debitMemoClsAmt)
    {
        if (status == VendorReturnStatus.Void)
        {
            throw new DomainException(VoidCode, returnNo);
        }
        return debitMemoClsAmt is null or 0m;
    }
}
