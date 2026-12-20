using System.Globalization;
using Microsoft.Extensions.Localization;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// The line summary and receipt progress of a purchase order (entry-frame.md 5.1·5.2): ordered quantity, received
/// <c>n / m (p%)</c> and amount in the document currency. The frame passes only the lines kept (marked for delete left out).
/// </summary>
public static class PurchaseOrderSummary
{
    public static IReadOnlyList<LineStat> Of(
        IReadOnlyList<PurchaseOrderLine> lines, PurchaseOrderDecimals decimals, CultureInfo culture, IStringLocalizer localizer)
    {
        var ordered = lines.Sum(l => l.PoQty ?? 0m);
        var received = lines.Sum(l => l.ReceivedQty);
        var amount = lines.Sum(l => l.PoAmt ?? 0m);
        var percent = ordered == 0m ? 0m : Math.Round(received / ordered * 100m, 0, MidpointRounding.AwayFromZero);
        return
        [
            new("qty", localizer["Mm.PurchaseOrder.SummaryQty"], Qty(ordered, decimals, culture)),
            new("received", localizer["Mm.PurchaseOrder.SummaryReceived"],
                $"{Qty(received, decimals, culture)} / {Qty(ordered, decimals, culture)} ({percent.ToString("N0", culture)}%)"),
            new("amount", localizer["Mm.PurchaseOrder.SummaryAmount"],
                $"{amount.ToString("N" + decimals.Amount.ToString(CultureInfo.InvariantCulture), culture)} {decimals.CurrencyCode}"),
        ];
    }

    /// <summary>"received / ordered" of one line, in the quantity decimals.</summary>
    public static string Progress(PurchaseOrderLine line, PurchaseOrderDecimals decimals, CultureInfo culture) =>
        $"{Qty(line.ReceivedQty, decimals, culture)} / {Qty(line.PoQty ?? 0m, decimals, culture)}";

    private static string Qty(decimal value, PurchaseOrderDecimals decimals, CultureInfo culture) =>
        value.ToString("N" + decimals.Qty.ToString(CultureInfo.InvariantCulture), culture);
}
