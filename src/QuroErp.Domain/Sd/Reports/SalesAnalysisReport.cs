using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// The views of the sales analysis screen: the grouping (customer, item, item 2, item × customer, sales rep, item class) and the
/// summary or detail of it (SD-BR-952 to SD-BR-959, SD-BR-965, SD-BR-966).
/// </summary>
public enum SalesAnalysisView
{
    /// <summary>SD-BR-952: per customer and document type.</summary>
    Customer,

    /// <summary>SD-BR-953: per document of the chosen customers, with a running total per customer.</summary>
    CustomerDetail,

    /// <summary>SD-BR-956: per item class, order and net sales qty and amount.</summary>
    Item,

    /// <summary>SD-BR-957: per item of one item class.</summary>
    Item2,

    /// <summary>SD-BR-958: per sales line, by item class, item, document date and number.</summary>
    ItemCustomer,

    /// <summary>SD-BR-959: per sales line of one item.</summary>
    ItemDetail,

    /// <summary>SD-BR-954: per sales rep of the invoice.</summary>
    Rep,

    /// <summary>SD-BR-955: per document by sales rep, customer and number, with a subtotal per sales rep.</summary>
    RepDetail,

    /// <summary>SD-BR-965, SD-BR-966: per item class, the sales and credit of each month of one year.</summary>
    Class,
}

/// <summary>
/// A sales line as stored: an invoice or Credit Memo line, not void (SD-BR-951). Qty and amounts of a Credit Memo are stored
/// negative (SD-BR-201, SD-BR-209), so the sum of the lines is the net sales. Amount and SupplyAmt are in the document currency;
/// they differ only on a VAT-included document (BC-BR-544). CustomerRep is the customer's own sales rep, Rep the invoice's.
/// </summary>
public sealed record SalesLine(
    long SalesInvoiceId, long SalesInvoiceLineId, string Type, string DnNo, DateOnly DnDt, long CustomerId, string CustomerName,
    string? CustomerRep, string? Rep, long? ItemId, string? ItemCd, string? ItemName, string? ItemClass, decimal Qty, decimal Price,
    decimal Amount, decimal SupplyAmt, string CurrencyCode, decimal ExchangeRate)
{
    /// <summary>The Credit Memo document type; every other type that is not void counts as an invoice.</summary>
    public const string CreditMemoType = "CM";

    /// <summary>The invoice document type.</summary>
    public const string InvoiceType = "IV";

    public bool CreditMemo => Type == CreditMemoType;

    /// <summary>
    /// The supply amount the report counts (SD-BR-981): a line stored before the supply amount existed (0 with an amount) counts
    /// its amount, as a line without VAT included does.
    /// </summary>
    public decimal ReportSupplyAmt => SupplyAmt == 0 && Amount != 0 ? Amount : SupplyAmt;
}

/// <summary>A sales order line dated in the period, for the order columns of SD-BR-956. Amounts are in the order currency.</summary>
public sealed record SalesOrderClassLine(
    string? ItemClass, decimal Qty, decimal Amount, decimal SupplyAmt, string CurrencyCode, decimal ExchangeRate)
{
    /// <summary>The supply amount the report counts, as <see cref="SalesLine.ReportSupplyAmt"/>.</summary>
    public decimal ReportSupplyAmt => SupplyAmt == 0 && Amount != 0 ? Amount : SupplyAmt;
}

/// <summary>An item of SD-BR-957 with its use flag and current stock (every warehouse, location and lot).</summary>
public sealed record SalesItem(long ItemId, string ItemCd, string? ItemName, string? ItemClass, string? ValidFlag, decimal OnhandQty);

/// <summary>SD-BR-952: a customer and document type, the net amount and the customer's sales rep.</summary>
public sealed record CustomerSales(long CustomerId, string CustomerName, string Type, decimal Amount, string? Rep);

/// <summary>SD-BR-953: a document of a customer with the customer's running total.</summary>
public sealed record CustomerSalesDetail(
    long SalesInvoiceId, long CustomerId, string CustomerName, DateOnly DnDt, string DnNo, string Type, decimal Amount, decimal RunningAmt);

/// <summary>SD-BR-956: an item class with the order, net sales and difference qty and amount.</summary>
public sealed record ClassSales(
    string? ItemClass, decimal SoQty, decimal SoAmt, decimal SalesQty, decimal SalesAmt, decimal DiffQty, decimal DiffAmt);

/// <summary>SD-BR-957: an item with its current stock and net sales.</summary>
public sealed record ItemSales(
    long ItemId, string? ItemClass, bool Inactive, string ItemCd, string? ItemName, decimal OnhandQty, decimal SalesQty, decimal SalesAmt);

/// <summary>SD-BR-958: a sales line with its item and customer.</summary>
public sealed record ItemCustomerSales(
    long SalesInvoiceLineId, string? ItemClass, string? ItemCd, string? ItemName, decimal Qty, decimal Amount, string CustomerName,
    DateOnly DnDt, string DnNo);

/// <summary>SD-BR-959: a sales line of one item. The price is the document's (CurrencyCode); the amount is in the base currency.</summary>
public sealed record ItemSalesDetail(
    long SalesInvoiceLineId, string? ItemClass, string? ItemCd, DateOnly DnDt, string DnNo, string CustomerName, decimal Qty,
    decimal Price, string CurrencyCode, decimal Amount);

/// <summary>SD-BR-954: a sales rep (null: no sales rep) and the net amount.</summary>
public sealed record RepSales(string? Rep, decimal Amount);

/// <summary>SD-BR-955: a document of a sales rep, or the sales rep's subtotal row (Subtotal, no document).</summary>
public sealed record RepSalesDetail(
    string? Rep, string? CustomerName, long? SalesInvoiceId, string? DnNo, DateOnly? DnDt, decimal Amount, bool Subtotal);

/// <summary>
/// SD-BR-965: an item class with the sales (invoices) and credit (Credit Memos, shown positive) of each month, January first.
/// </summary>
public sealed record ClassYearSales(string? ItemClass, IReadOnlyList<decimal> Sales, IReadOnlyList<decimal> Credit)
{
    public decimal TotalSales => Sales.Sum();

    public decimal TotalCredit => Credit.Sum();

    /// <summary>Net sales = sales − credit.</summary>
    public decimal TotalActual => TotalSales - TotalCredit;
}

/// <summary>
/// Sales analysis (SD-BR-951 to SD-BR-959, SD-BR-965, SD-BR-966, SD-BR-970, SD-BR-981): every view groups the same sales lines.
/// Each line counts its supply amount in the base currency at the document's rate, rounded per line, so every view of the same
/// period and conditions has the same net total (SD-BR-970).
/// </summary>
public static class SalesAnalysisReport
{
    /// <summary>How many years back the item class view offers (SD-BR-965: this year and the 9 before).</summary>
    public const int YearsBack = 9;

    /// <summary>
    /// Days before the end date where the default period of a view starts: 0 for the customer and sales rep summaries (today to
    /// today), 7 for the item views, 120 for the details (SD-BR-952 to SD-BR-959).
    /// </summary>
    public static int DefaultDays(SalesAnalysisView view) => view switch
    {
        SalesAnalysisView.Customer or SalesAnalysisView.Rep => 0,
        SalesAnalysisView.Item or SalesAnalysisView.Item2 or SalesAnalysisView.ItemCustomer => 7,
        _ => 120,
    };

    /// <summary>
    /// The document date period of a view. Without dates it is the view's default ending today; a missing start is the view's
    /// days before the end, a missing end is today. The item class view is the whole year (this year by default).
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(SalesAnalysisView view, DateOnly? from, DateOnly? to, int? year, DateOnly today)
    {
        if (view == SalesAnalysisView.Class)
        {
            var y = year is { } given && given >= today.Year - YearsBack && given <= today.Year ? given : today.Year;
            return (new DateOnly(y, 1, 1), new DateOnly(y, 12, 31));
        }
        var end = to ?? today;
        return (from ?? end.AddDays(-DefaultDays(view)), end);
    }

    /// <summary>The supply amount of a line in the base currency at the document's rate (SD-BR-981).</summary>
    public static decimal BaseAmount(SalesLine line, string baseCurrencyCode, IAmountRounder rounder) =>
        ExchangeRate.BaseAmount(line.ReportSupplyAmt, line.ExchangeRate, baseCurrencyCode, rounder, RoundingMode.HalfUp);

    /// <summary>
    /// SD-BR-952: per customer and document type (invoices first), the net amount and the customer's sales rep, by customer
    /// name.
    /// </summary>
    public static IReadOnlyList<CustomerSales> ByCustomer(IEnumerable<SalesLine> lines, string baseCurrencyCode, IAmountRounder rounder) =>
    [
        .. lines
            .GroupBy(l => (l.CustomerId, Type: l.CreditMemo ? SalesLine.CreditMemoType : SalesLine.InvoiceType))
            .Select(g => new CustomerSales(
                g.Key.CustomerId, g.First().CustomerName, g.Key.Type, g.Sum(l => BaseAmount(l, baseCurrencyCode, rounder)), g.First().CustomerRep))
            .OrderBy(c => c.CustomerName, StringComparer.Ordinal)
            .ThenBy(c => c.CustomerId)
            .ThenBy(c => c.Type == SalesLine.CreditMemoType ? 1 : 0),
    ];

    /// <summary>SD-BR-953: per document, by customer, document date and number, the amount and the customer's running total.</summary>
    public static IReadOnlyList<CustomerSalesDetail> CustomerDetail(
        IEnumerable<SalesLine> lines, string baseCurrencyCode, IAmountRounder rounder)
    {
        var rows = new List<CustomerSalesDetail>();
        foreach (var customer in Documents(lines, baseCurrencyCode, rounder)
                     .OrderBy(d => d.Line.CustomerName, StringComparer.Ordinal).ThenBy(d => d.Line.CustomerId)
                     .ThenBy(d => d.Line.DnDt).ThenBy(d => d.Line.DnNo, StringComparer.Ordinal).ThenBy(d => d.Line.SalesInvoiceId)
                     .GroupBy(d => d.Line.CustomerId))
        {
            var running = 0m;
            foreach (var (line, amount) in customer)
            {
                running += amount;
                rows.Add(new CustomerSalesDetail(
                    line.SalesInvoiceId, line.CustomerId, line.CustomerName, line.DnDt, line.DnNo, line.CreditMemo ? SalesLine.CreditMemoType : SalesLine.InvoiceType,
                    amount, running));
            }
        }
        return rows;
    }

    /// <summary>
    /// SD-BR-956: per item class (by class), the order qty and amount of the order lines dated in the period, the net sales qty
    /// and amount, and the difference (order − net sales). A class with only orders or only sales shows too.
    /// </summary>
    public static IReadOnlyList<ClassSales> ByItemClass(
        IEnumerable<SalesOrderClassLine> orders, IEnumerable<SalesLine> lines, string baseCurrencyCode, IAmountRounder rounder)
    {
        var so = orders.GroupBy(o => o.ItemClass ?? string.Empty).ToDictionary(
            g => g.Key,
            g => (Qty: g.Sum(o => o.Qty),
                  Amt: g.Sum(o => ExchangeRate.BaseAmount(o.ReportSupplyAmt, o.ExchangeRate, baseCurrencyCode, rounder, RoundingMode.HalfUp))),
            StringComparer.Ordinal);
        var sales = lines.GroupBy(l => l.ItemClass ?? string.Empty).ToDictionary(
            g => g.Key, g => (Qty: g.Sum(l => l.Qty), Amt: g.Sum(l => BaseAmount(l, baseCurrencyCode, rounder))), StringComparer.Ordinal);
        return
        [
            .. so.Keys.Union(sales.Keys).Order(StringComparer.Ordinal).Select(c =>
            {
                var (soQty, soAmt) = so.GetValueOrDefault(c);
                var (salesQty, salesAmt) = sales.GetValueOrDefault(c);
                return new ClassSales(c.Length == 0 ? null : c, soQty, soAmt, salesQty, salesAmt, soQty - salesQty, soAmt - salesAmt);
            }),
        ];
    }

    /// <summary>
    /// SD-BR-957: per item of the filter, by item class and item code, the not-in-use mark, the current stock and the net sales
    /// qty and amount. An item without sales in the period shows with 0.
    /// </summary>
    public static IReadOnlyList<ItemSales> ByItem(
        IEnumerable<SalesItem> items, IEnumerable<SalesLine> lines, string baseCurrencyCode, IAmountRounder rounder)
    {
        var sales = lines.Where(l => l.ItemId is not null).GroupBy(l => l.ItemId!.Value)
            .ToDictionary(g => g.Key, g => (Qty: g.Sum(l => l.Qty), Amt: g.Sum(l => BaseAmount(l, baseCurrencyCode, rounder))));
        return
        [
            .. items
                .OrderBy(i => i.ItemClass, StringComparer.Ordinal).ThenBy(i => i.ItemCd, StringComparer.Ordinal).ThenBy(i => i.ItemId)
                .Select(i =>
                {
                    var (qty, amt) = sales.GetValueOrDefault(i.ItemId);
                    return new ItemSales(i.ItemId, i.ItemClass, i.ValidFlag == "N", i.ItemCd, i.ItemName, i.OnhandQty, qty, amt);
                }),
        ];
    }

    /// <summary>SD-BR-958: every sales line by item class, item code, document date and number.</summary>
    public static IReadOnlyList<ItemCustomerSales> ItemCustomer(IEnumerable<SalesLine> lines, string baseCurrencyCode, IAmountRounder rounder) =>
    [
        .. lines
            .OrderBy(l => l.ItemClass, StringComparer.Ordinal).ThenBy(l => l.ItemCd, StringComparer.Ordinal)
            .ThenBy(l => l.DnDt).ThenBy(l => l.DnNo, StringComparer.Ordinal).ThenBy(l => l.SalesInvoiceLineId)
            .Select(l => new ItemCustomerSales(
                l.SalesInvoiceLineId, l.ItemClass, l.ItemCd, l.ItemName, l.Qty, BaseAmount(l, baseCurrencyCode, rounder), l.CustomerName, l.DnDt,
                l.DnNo)),
    ];

    /// <summary>SD-BR-959: the sales lines of one item by document date and number, with the document's price.</summary>
    public static IReadOnlyList<ItemSalesDetail> ItemDetail(IEnumerable<SalesLine> lines, string baseCurrencyCode, IAmountRounder rounder) =>
    [
        .. lines
            .OrderBy(l => l.DnDt).ThenBy(l => l.DnNo, StringComparer.Ordinal).ThenBy(l => l.SalesInvoiceLineId)
            .Select(l => new ItemSalesDetail(
                l.SalesInvoiceLineId, l.ItemClass, l.ItemCd, l.DnDt, l.DnNo, l.CustomerName, l.Qty, l.Price, l.CurrencyCode,
                BaseAmount(l, baseCurrencyCode, rounder))),
    ];

    /// <summary>
    /// SD-BR-954, SD-BR-951: per sales rep of the invoice, by sales rep, the net amount. Invoices without a sales rep are one row
    /// (Rep null) after the others.
    /// </summary>
    public static IReadOnlyList<RepSales> ByRep(IEnumerable<SalesLine> lines, string baseCurrencyCode, IAmountRounder rounder) =>
    [
        .. lines
            .GroupBy(l => RepOf(l) ?? string.Empty)
            .Select(g => new RepSales(g.Key.Length == 0 ? null : g.Key, g.Sum(l => BaseAmount(l, baseCurrencyCode, rounder))))
            .OrderBy(r => r.Rep is null ? 1 : 0).ThenBy(r => r.Rep, StringComparer.Ordinal),
    ];

    /// <summary>
    /// SD-BR-955: per document by sales rep (no sales rep last), customer and document number, the amount, and after each sales
    /// rep's documents a subtotal row.
    /// </summary>
    public static IReadOnlyList<RepSalesDetail> RepDetail(IEnumerable<SalesLine> lines, string baseCurrencyCode, IAmountRounder rounder)
    {
        var rows = new List<RepSalesDetail>();
        foreach (var rep in Documents(lines, baseCurrencyCode, rounder)
                     .GroupBy(d => RepOf(d.Line) ?? string.Empty)
                     .OrderBy(g => g.Key.Length == 0 ? 1 : 0).ThenBy(g => g.Key, StringComparer.Ordinal))
        {
            var name = rep.Key.Length == 0 ? null : rep.Key;
            foreach (var (line, amount) in rep.OrderBy(d => d.Line.CustomerName, StringComparer.Ordinal)
                         .ThenBy(d => d.Line.DnNo, StringComparer.Ordinal).ThenBy(d => d.Line.SalesInvoiceId))
            {
                rows.Add(new RepSalesDetail(name, line.CustomerName, line.SalesInvoiceId, line.DnNo, line.DnDt, amount, Subtotal: false));
            }
            rows.Add(new RepSalesDetail(name, null, null, null, null, rep.Sum(d => d.Amount), Subtotal: true));
        }
        return rows;
    }

    /// <summary>
    /// SD-BR-965, SD-BR-966: per item class (by class), the sales (invoice lines) and the credit (Credit Memo lines, positive) of
    /// each month of the lines' document dates.
    /// </summary>
    public static IReadOnlyList<ClassYearSales> ByClassYear(IEnumerable<SalesLine> lines, string baseCurrencyCode, IAmountRounder rounder) =>
    [
        .. lines
            .GroupBy(l => l.ItemClass ?? string.Empty)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var sales = new decimal[12];
                var credit = new decimal[12];
                foreach (var line in g)
                {
                    var amount = BaseAmount(line, baseCurrencyCode, rounder);
                    if (line.CreditMemo)
                    {
                        credit[line.DnDt.Month - 1] -= amount;
                    }
                    else
                    {
                        sales[line.DnDt.Month - 1] += amount;
                    }
                }
                return new ClassYearSales(g.Key.Length == 0 ? null : g.Key, sales, credit);
            }),
    ];

    // SD-BR-951: the sales rep is the invoice's; blank counts as none
    private static string? RepOf(SalesLine line) => string.IsNullOrWhiteSpace(line.Rep) ? null : line.Rep.Trim();

    // One entry per document: its first line (for the header values) and the sum of its lines in the base currency
    private static IEnumerable<(SalesLine Line, decimal Amount)> Documents(
        IEnumerable<SalesLine> lines, string baseCurrencyCode, IAmountRounder rounder) =>
        lines.GroupBy(l => l.SalesInvoiceId).Select(g => (g.First(), g.Sum(l => BaseAmount(l, baseCurrencyCode, rounder))));
}
