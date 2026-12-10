using System.Globalization;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>The rows of the monthly report, in the order shown (SD-BR-811). The values are read by the monthly report SQL.</summary>
public enum MonthlyItem
{
    /// <summary>Invoices plus Credit Memos.</summary>
    Sales = 0,
    Invoice = 1,

    /// <summary>Credit Memos, negative.</summary>
    CreditMemo = 2,

    /// <summary>Credit Memo amounts applied to invoices, by the clearing line date.</summary>
    AppliedCredit = 3,
    GoodsReceipt = 4,

    /// <summary>AP balance (MM-BR-971) at each month end, the as-of date for this month.</summary>
    ApBalance = 5,
    Payment = 6,

    /// <summary>The month's inventory amount: the sum of its monthly inventory rows.</summary>
    Inventory = 7,

    /// <summary>AR balance (SD-BR-801) at each month end, the as-of date for this month.</summary>
    ArBalance = 8,
    Receipt = 9,
}

/// <summary>
/// A dated amount of a flow item (SD-BR-811): an invoice, Credit Memo, applied credit line, goods receipt, payment or receipt, in its
/// document currency. Its base amount is TotBaseAmt in the share of Amount to TotAmt when TotAmt is not 0 (the stored base amount of
/// the document), otherwise Amount at ExchangeRate.
/// </summary>
public sealed record MonthlyFlow(MonthlyItem Item, DateOnly Dt, decimal Amount, decimal TotAmt, decimal TotBaseAmt, decimal ExchangeRate);

/// <summary>The sum of a month's monthly inventory amounts (mm_monthly_inventory.bal_amt); YearMonth is yyyyMM.</summary>
public sealed record MonthlyInventory(string YearMonth, decimal BalAmt);

/// <summary>
/// The periods of an as-of date (SD-BR-811): this year from January 1, the month before last and last month in full, this month up
/// to the as-of date.
/// </summary>
public sealed record MonthlyPeriods(DateOnly AsOf)
{
    public DateOnly YearFrom => new(AsOf.Year, 1, 1);
    public DateOnly ThisFrom => new(AsOf.Year, AsOf.Month, 1);
    public DateOnly PrevFrom => ThisFrom.AddMonths(-1);
    public DateOnly PrevTo => ThisFrom.AddDays(-1);
    public DateOnly M2From => ThisFrom.AddMonths(-2);
    public DateOnly M2To => PrevFrom.AddDays(-1);

    /// <summary>The first day any column reads: January 1, or the month before last when it is in the year before.</summary>
    public DateOnly From => M2From < YearFrom ? M2From : YearFrom;

    public static string YearMonthOf(DateOnly day) => day.ToString("yyyyMM", CultureInfo.InvariantCulture);
}

/// <summary>A row's values in the base currency: this year, the month before last, last month and this month.</summary>
public sealed record MonthlyValues(decimal ThisYear, decimal M2Month, decimal PrevMonth, decimal ThisMonth)
{
    public MonthlyValues Add(MonthlyValues o) =>
        new(ThisYear + o.ThisYear, M2Month + o.M2Month, PrevMonth + o.PrevMonth, ThisMonth + o.ThisMonth);
}

/// <summary>A row of the monthly report.</summary>
public sealed record MonthlyRow(MonthlyItem Item, MonthlyValues Values);

/// <summary>Monthly report (SD-BR-811, SD-BR-801, MM-BR-971).</summary>
public static class MonthlyReport
{
    /// <summary>
    /// SD-BR-811: every item of the report in the base currency. Flow items sum their dated amounts of each period; Sales is Invoice
    /// plus Credit Memo. AP and AR balances are the as-of balances (MM-BR-971, SD-BR-801) at the end of the month before last and
    /// last month and on the as-of date, each document's base balance its stored base total in the share of its balance to its total
    /// (SD-BR-821). Inventory is the sum of the month's inventory amounts. A balance item shows its as-of value in the year column.
    /// </summary>
    public static IReadOnlyList<MonthlyRow> Build(
        MonthlyPeriods periods, IEnumerable<MonthlyFlow> flows, IEnumerable<ArAgingDocument> arDocuments,
        IEnumerable<ArClearing> arClearings, IEnumerable<ApStatusDocument> apDocuments, IEnumerable<ApStatusClearing> apClearings,
        IEnumerable<MonthlyInventory> inventory, string baseCurrencyCode, IAmountRounder rounder)
    {
        var based = flows.Select(f => (f.Item, f.Dt, Base: BaseOf(f, baseCurrencyCode, rounder))).ToList();
        MonthlyValues Flow(MonthlyItem item)
        {
            var mine = based.Where(f => f.Item == item).ToList();
            decimal Sum(DateOnly from, DateOnly to) => mine.Where(f => f.Dt >= from && f.Dt <= to).Sum(f => f.Base);
            return new(Sum(periods.YearFrom, periods.AsOf), Sum(periods.M2From, periods.M2To), Sum(periods.PrevFrom, periods.PrevTo),
                Sum(periods.ThisFrom, periods.AsOf));
        }

        var invoice = Flow(MonthlyItem.Invoice);
        var creditMemo = Flow(MonthlyItem.CreditMemo);
        var ar = Balance(periods, d => ArBalance(arDocuments, arClearings, d, baseCurrencyCode, rounder));
        var ap = Balance(periods, d => ApBalance(apDocuments, apClearings, d, baseCurrencyCode, rounder));
        var byMonth = inventory.GroupBy(i => i.YearMonth).ToDictionary(g => g.Key, g => g.Sum(i => i.BalAmt), StringComparer.Ordinal);
        decimal Inventory(DateOnly day) => byMonth.GetValueOrDefault(MonthlyPeriods.YearMonthOf(day));
        var thisInventory = Inventory(periods.AsOf);

        return
        [
            new(MonthlyItem.Sales, invoice.Add(creditMemo)),
            new(MonthlyItem.Invoice, invoice),
            new(MonthlyItem.CreditMemo, creditMemo),
            new(MonthlyItem.AppliedCredit, Flow(MonthlyItem.AppliedCredit)),
            new(MonthlyItem.GoodsReceipt, Flow(MonthlyItem.GoodsReceipt)),
            new(MonthlyItem.ApBalance, ap),
            new(MonthlyItem.Payment, Flow(MonthlyItem.Payment)),
            new(MonthlyItem.Inventory, new(thisInventory, Inventory(periods.M2From), Inventory(periods.PrevFrom), thisInventory)),
            new(MonthlyItem.ArBalance, ar),
            new(MonthlyItem.Receipt, Flow(MonthlyItem.Receipt)),
        ];
    }

    /// <summary>A flow amount in the base currency: the stored base total in its share, or the amount at its exchange rate.</summary>
    public static decimal BaseOf(MonthlyFlow flow, string baseCurrencyCode, IAmountRounder rounder) =>
        flow.TotAmt != 0
            ? rounder.Round(flow.TotBaseAmt * flow.Amount / flow.TotAmt, baseCurrencyCode, RoundingMode.HalfUp)
            : ExchangeRate.BaseAmount(flow.Amount, flow.ExchangeRate, baseCurrencyCode, rounder, RoundingMode.HalfUp);

    /// <summary>
    /// SD-BR-801: the AR balance on a day in the base currency, the documents dated on or before it with their clearing lines dated on
    /// or before it. It equals the base total of the AR aging report of that day (SD-BR-803, SD-BR-821).
    /// </summary>
    public static decimal ArBalance(
        IEnumerable<ArAgingDocument> documents, IEnumerable<ArClearing> clearings, DateOnly day, string baseCurrencyCode,
        IAmountRounder rounder)
    {
        var byDocument = clearings.ToLookup(c => c.DocumentId);
        return documents.Where(d => d.DnDt <= day)
            .Sum(d => Share(d.TotBaseAmt, ArAgingReport.BalanceOf(d, byDocument[d.Id], day), d.TotAmt, baseCurrencyCode, rounder));
    }

    /// <summary>
    /// MM-BR-971: the AP balance on a day in the base currency, the supplier invoices dated on or before it with their payment lines
    /// dated on or before it. It equals the base total of the AP status report of that day (MM-BR-974, MM-BR-981).
    /// </summary>
    public static decimal ApBalance(
        IEnumerable<ApStatusDocument> documents, IEnumerable<ApStatusClearing> clearings, DateOnly day, string baseCurrencyCode,
        IAmountRounder rounder)
    {
        var byDocument = clearings.ToLookup(c => c.DocumentId);
        return documents.Where(d => d.InvoiceDt <= day)
            .Sum(d => Share(d.TotBaseAmt, ApStatusReport.BalanceOf(d, byDocument[d.Id], day), d.TotAmt, baseCurrencyCode, rounder));
    }

    private static MonthlyValues Balance(MonthlyPeriods periods, Func<DateOnly, decimal> at)
    {
        var asOf = at(periods.AsOf);
        return new(asOf, at(periods.M2To), at(periods.PrevTo), asOf);
    }

    private static decimal Share(decimal totBaseAmt, decimal balance, decimal totAmt, string baseCurrencyCode, IAmountRounder rounder) =>
        totAmt == 0 || balance == 0 ? 0 : rounder.Round(totBaseAmt * balance / totAmt, baseCurrencyCode, RoundingMode.HalfUp);
}
