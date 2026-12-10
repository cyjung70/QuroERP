using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// A line of a closed order, as stored: what the lost sales order report reads (SD-BR-962, SD-BR-963). OnhandQty is the item's
/// current stock over every warehouse. SoAmt and SupplyAmt are the line's stored amount and supply amount; they differ only on a
/// VAT-included order (BC-BR-544).
/// </summary>
public sealed record LostOrderLine(
    long SalesOrderLineId, string? ItemClass, string? ItemCd, string? ItemName, string SoNo, string CustomerName, DateOnly SoDt,
    DateOnly? DueDt, decimal OnhandQty, decimal SoQty, decimal SoPrc, decimal DcRate, decimal SoAmt, decimal SupplyAmt,
    string CurrencyCode, decimal ExchangeRate)
{
    /// <summary>
    /// The supply amount the report counts: a line stored before the supply amount existed (0 with an amount) counts its amount,
    /// as a line without VAT included does.
    /// </summary>
    public decimal ReportSupplyAmt => SupplyAmt == 0 && SoAmt != 0 ? SoAmt : SupplyAmt;
}

/// <summary>One item class of the summary: order, shipped and lost qty and amounts, amounts in the base currency.</summary>
public sealed record LostOrderClass(
    string? ItemClass, decimal SoQty, decimal SoAmt, decimal SalesQty, decimal SalesAmt, decimal LostQty, decimal LostAmt);

/// <summary>One lost order line of the detail; the price is the document's, the lost amount in the base currency.</summary>
public sealed record LostOrderDetail(
    long SalesOrderLineId, string? ItemClass, string? ItemCd, string? ItemName, string SoNo, string CustomerName, DateOnly SoDt,
    DateOnly? DueDt, decimal OnhandQty, decimal SoQty, decimal ShippedQty, decimal LostQty, decimal SoPrc, string CurrencyCode,
    decimal LostAmt);

/// <summary>Lost sales order report and its detail (SD-BR-962, SD-BR-963, SD-BR-981).</summary>
public static class LostSalesOrderReport
{
    /// <summary>Days before the end date where the default period starts (SD-BR-962).</summary>
    public const int DefaultDays = 7;

    /// <summary>
    /// SD-BR-962: the order date period. Without dates it is 7 days ago to today; a missing start is 7 days before the end, a
    /// missing end is today.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? today;
        return (from ?? end.AddDays(-DefaultDays), end);
    }

    /// <summary>
    /// SD-BR-962, SD-BR-981: per item class, by class (lines without a class last), the closed orders' qty and supply amount, the
    /// shipped qty and amount, and the lost qty and amount. Lost qty = order qty − shipped qty of the lines where it is above 0;
    /// lost amount = round(lost qty × price × (1 + discount rate / 100)) (SD-BR-005). A shipped amount is its shipment lines' qty ×
    /// price × (1 + discount rate / 100). Each amount is cut to its supply share on a VAT-included order and taken to the base
    /// currency at the order's rate, so the lost columns match the detail's totals.
    /// </summary>
    public static IReadOnlyList<LostOrderClass> Summarize(
        IEnumerable<LostOrderLine> lines, IEnumerable<OpenOrderShipment> shipments, string baseCurrencyCode, IAmountRounder rounder)
    {
        var shipped = shipments.ToLookup(s => s.SalesOrderLineId);
        return [.. lines
            .GroupBy(l => l.ItemClass ?? string.Empty)
            .Select(g =>
            {
                decimal soQty = 0, soAmt = 0, salesQty = 0, salesAmt = 0, lostQty = 0, lostAmt = 0;
                foreach (var l in g)
                {
                    var lineShipments = shipped[l.SalesOrderLineId].ToList();
                    var shippedQty = lineShipments.Sum(s => s.ShipQty);
                    soQty += l.SoQty;
                    soAmt += ToBase(l, l.ReportSupplyAmt, baseCurrencyCode, rounder);
                    salesQty += shippedQty;
                    salesAmt += lineShipments.Sum(s => Supply(l, s.ShipQty, s.ShipPrc, s.DcRate, baseCurrencyCode, rounder));
                    var lost = l.SoQty - shippedQty;
                    if (lost > 0)
                    {
                        lostQty += lost;
                        lostAmt += Supply(l, lost, l.SoPrc, l.DcRate, baseCurrencyCode, rounder);
                    }
                }
                return new LostOrderClass(g.First().ItemClass, soQty, soAmt, salesQty, salesAmt, lostQty, lostAmt);
            })
            .OrderBy(c => c.ItemClass is null)
            .ThenBy(c => c.ItemClass, StringComparer.Ordinal)];
    }

    /// <summary>
    /// SD-BR-963: the closed order lines whose lost qty (order qty − shipped qty) is above 0, by item class (no class last), item
    /// code and order number. Lost amount = round(lost qty × price × (1 + discount rate / 100)) (SD-BR-005), its supply share on a
    /// VAT-included order, in the base currency at the order's rate (SD-BR-981).
    /// </summary>
    public static IReadOnlyList<LostOrderDetail> Detail(
        IEnumerable<LostOrderLine> lines, IEnumerable<OpenOrderShipment> shipments, string baseCurrencyCode, IAmountRounder rounder)
    {
        var shipped = shipments.ToLookup(s => s.SalesOrderLineId);
        return [.. lines
            .Select(l => (Line: l, Shipped: shipped[l.SalesOrderLineId].Sum(s => s.ShipQty)))
            .Where(x => x.Line.SoQty - x.Shipped > 0)
            .OrderBy(x => x.Line.ItemClass is null)
            .ThenBy(x => x.Line.ItemClass, StringComparer.Ordinal)
            .ThenBy(x => x.Line.ItemCd, StringComparer.Ordinal)
            .ThenBy(x => x.Line.SoNo, StringComparer.Ordinal)
            .ThenBy(x => x.Line.SalesOrderLineId)
            .Select(x =>
            {
                var l = x.Line;
                var lost = l.SoQty - x.Shipped;
                return new LostOrderDetail(
                    l.SalesOrderLineId, l.ItemClass, l.ItemCd, l.ItemName, l.SoNo, l.CustomerName, l.SoDt, l.DueDt, l.OnhandQty, l.SoQty,
                    x.Shipped, lost, l.SoPrc, l.CurrencyCode, Supply(l, lost, l.SoPrc, l.DcRate, baseCurrencyCode, rounder));
            })];
    }

    // qty × price with the discount in the document currency (SD-BR-005), its supply share (BC-BR-544), then the base currency
    private static decimal Supply(
        LostOrderLine line, decimal qty, decimal price, decimal dcRate, string baseCurrencyCode, IAmountRounder rounder)
    {
        var amount = SalesOrderEntryRules.LineAmount(qty, price, dcRate, rounder.DecimalsOf(line.CurrencyCode));
        var supply = line.SoAmt != 0 && line.ReportSupplyAmt != line.SoAmt
            ? rounder.Round(amount * line.ReportSupplyAmt / line.SoAmt, line.CurrencyCode)
            : amount;
        return ToBase(line, supply, baseCurrencyCode, rounder);
    }

    private static decimal ToBase(LostOrderLine line, decimal amount, string baseCurrencyCode, IAmountRounder rounder) =>
        ExchangeRate.BaseAmount(amount, line.ExchangeRate, baseCurrencyCode, rounder, RoundingMode.HalfUp);
}
