using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// A line of an order that is not closed, as stored: what the open sales order report reads (SD-BR-960, SD-BR-961). SoAmt and
/// SupplyAmt are the line's stored amount and supply amount; they differ only on a VAT-included order (BC-BR-544).
/// </summary>
public sealed record OpenOrderLine(
    long SalesOrderLineId, long CustomerId, string CustomerName, string SoNo, DateOnly SoDt, DateOnly? DueDt, string? ItemCd,
    string? ItemName, decimal SoQty, decimal SoPrc, decimal DcRate, decimal SoAmt, decimal SupplyAmt, string CurrencyCode,
    decimal ExchangeRate)
{
    /// <summary>
    /// The supply amount the report counts: a line stored before the supply amount existed (0 with an amount) counts its amount,
    /// as a line without VAT included does.
    /// </summary>
    public decimal ReportSupplyAmt => SupplyAmt == 0 && SoAmt != 0 ? SoAmt : SupplyAmt;
}

/// <summary>A shipment line, not void, of an order line: directly, or through the bill-first invoice line it ships (SD-BR-176).</summary>
public sealed record OpenOrderShipment(long SalesOrderLineId, decimal ShipQty, decimal ShipPrc, decimal DcRate);

/// <summary>One customer of the summary, amounts in the base currency.</summary>
public sealed record OpenOrderCustomer(long CustomerId, string CustomerName, decimal SoAmt, decimal ShippedAmt, decimal RemainAmt);

/// <summary>One order line of the detail with qty still to ship; the price is the document's, the amount in the base currency.</summary>
public sealed record OpenOrderDetail(
    long SalesOrderLineId, long CustomerId, string CustomerName, string? ItemCd, string? ItemName, string SoNo, DateOnly SoDt,
    DateOnly? DueDt, decimal SoQty, decimal ShippedQty, decimal RemainQty, decimal SoPrc, string CurrencyCode, decimal RemainAmt);

/// <summary>Open sales order report and its detail (SD-BR-960, SD-BR-961, SD-BR-981).</summary>
public static class OpenSalesOrderReport
{
    /// <summary>Days before the end date where the default period starts (SD-BR-960).</summary>
    public const int DefaultDays = 7;

    /// <summary>
    /// SD-BR-960: the order date period. Without dates it is 7 days ago to today; a missing start is 7 days before the end, a
    /// missing end is today.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? today;
        return (from ?? end.AddDays(-DefaultDays), end);
    }

    /// <summary>
    /// SD-BR-960, SD-BR-981: per customer, by name, the order amount, the shipped amount and what remains, in the base currency at
    /// the order's rate. The order amount is the lines' supply amount. A shipment line is qty × price × (1 + discount rate / 100)
    /// (SD-BR-005), cut to its supply share on a VAT-included order, so a fully shipped line leaves nothing and the remaining
    /// amount matches the detail's.
    /// </summary>
    public static IReadOnlyList<OpenOrderCustomer> Summarize(
        IEnumerable<OpenOrderLine> lines, IEnumerable<OpenOrderShipment> shipments, string baseCurrencyCode, IAmountRounder rounder)
    {
        var shipped = shipments.ToLookup(s => s.SalesOrderLineId);
        return [.. lines
            .GroupBy(l => l.CustomerId)
            .Select(g =>
            {
                var soAmt = g.Sum(l => ToBase(l, l.ReportSupplyAmt, baseCurrencyCode, rounder));
                var shippedAmt = g.Sum(l => shipped[l.SalesOrderLineId].Sum(s => Supply(l, s.ShipQty, s.ShipPrc, s.DcRate, baseCurrencyCode, rounder)));
                return new OpenOrderCustomer(g.Key, g.First().CustomerName, soAmt, shippedAmt, soAmt - shippedAmt);
            })
            .OrderBy(c => c.CustomerName, StringComparer.Ordinal)
            .ThenBy(c => c.CustomerId)];
    }

    /// <summary>
    /// SD-BR-961: the lines whose remaining qty (order qty − shipped qty) is not 0, by customer, order date (newest first) and
    /// order number. Remaining amount = round(remaining qty × price × (1 + discount rate / 100)) (SD-BR-005), its supply share on
    /// a VAT-included order, in the base currency at the order's rate (SD-BR-981).
    /// </summary>
    public static IReadOnlyList<OpenOrderDetail> Detail(
        IEnumerable<OpenOrderLine> lines, IEnumerable<OpenOrderShipment> shipments, string baseCurrencyCode, IAmountRounder rounder)
    {
        var shipped = shipments.ToLookup(s => s.SalesOrderLineId);
        return [.. lines
            .Select(l => (Line: l, Shipped: shipped[l.SalesOrderLineId].Sum(s => s.ShipQty)))
            .Where(x => x.Line.SoQty - x.Shipped != 0)
            .OrderBy(x => x.Line.CustomerName, StringComparer.Ordinal)
            .ThenBy(x => x.Line.CustomerId)
            .ThenByDescending(x => x.Line.SoDt)
            .ThenBy(x => x.Line.SoNo, StringComparer.Ordinal)
            .ThenBy(x => x.Line.SalesOrderLineId)
            .Select(x =>
            {
                var l = x.Line;
                var remain = l.SoQty - x.Shipped;
                return new OpenOrderDetail(
                    l.SalesOrderLineId, l.CustomerId, l.CustomerName, l.ItemCd, l.ItemName, l.SoNo, l.SoDt, l.DueDt, l.SoQty, x.Shipped,
                    remain, l.SoPrc, l.CurrencyCode, Supply(l, remain, l.SoPrc, l.DcRate, baseCurrencyCode, rounder));
            })];
    }

    // qty × price with the discount in the document currency (SD-BR-005), its supply share (BC-BR-544), then the base currency
    private static decimal Supply(
        OpenOrderLine line, decimal qty, decimal price, decimal dcRate, string baseCurrencyCode, IAmountRounder rounder)
    {
        var amount = SalesOrderEntryRules.LineAmount(qty, price, dcRate, rounder.DecimalsOf(line.CurrencyCode));
        var supply = line.SoAmt != 0 && line.ReportSupplyAmt != line.SoAmt
            ? rounder.Round(amount * line.ReportSupplyAmt / line.SoAmt, line.CurrencyCode)
            : amount;
        return ToBase(line, supply, baseCurrencyCode, rounder);
    }

    private static decimal ToBase(OpenOrderLine line, decimal amount, string baseCurrencyCode, IAmountRounder rounder) =>
        ExchangeRate.BaseAmount(amount, line.ExchangeRate, baseCurrencyCode, rounder, RoundingMode.HalfUp);
}
