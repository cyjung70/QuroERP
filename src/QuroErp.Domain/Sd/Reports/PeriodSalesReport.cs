using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// An invoice or Credit Memo of the year, not void: what the period sales report reads (SD-BR-951). A Credit Memo (Type CM) keeps
/// its amounts negative. Country and State are the customer's; Rep is the document's sales rep.
/// </summary>
public sealed record PeriodSalesDocument(
    long Id, long CustomerId, string CustomerName, string? Country, string? State, string? Rep, string Type, DateOnly DnDt,
    decimal SupplyAmt, decimal TotDnAmt, string CurrencyCode, decimal ExchangeRate)
{
    public bool IsCreditMemo => Type == ArAgingDocument.CreditMemoType;

    /// <summary>
    /// The supply amount the report counts (SD-BR-981): a document stored before the supply amount existed (0 with a total) counts
    /// its total, as a document without VAT does.
    /// </summary>
    public decimal ReportSupplyAmt => SupplyAmt == 0 && TotDnAmt != 0 ? TotDnAmt : SupplyAmt;
}

/// <summary>A line of a period sales document with its item class (null for a line without an item or class).</summary>
public sealed record PeriodSalesLine(long Id, long SalesInvoiceId, string? Class, decimal SupplyAmt, decimal DnAmt)
{
    /// <summary>The supply amount the report counts: a line stored before the supply amount existed counts its amount.</summary>
    public decimal ReportSupplyAmt => SupplyAmt == 0 && DnAmt != 0 ? DnAmt : SupplyAmt;
}

/// <summary>The row basis of the period sales report (SD-BR-966), in the order of its columns.</summary>
public enum PeriodSalesGrouping
{
    /// <summary>Item class.</summary>
    Class,

    /// <summary>Customer, region, item class.</summary>
    CustomerRegionClass,

    /// <summary>Region, item class.</summary>
    RegionClass,

    /// <summary>Item class, region.</summary>
    ClassRegion,

    /// <summary>Customer.</summary>
    Customer,

    /// <summary>Region: country and state.</summary>
    Region,

    /// <summary>The document's sales rep; documents without one are one row.</summary>
    Rep,
}

/// <summary>
/// What a row is about; only the parts of its grouping are set. Region is the customer's country and state (the country alone when
/// the state is empty, SD-BR-951). Rep null is "no rep".
/// </summary>
public sealed record PeriodSalesKey(long? CustomerId, string? CustomerName, string? Country, string? State, string? Class, string? Rep);

/// <summary>
/// One row: sales (invoices) and credit (Credit Memos, shown positive) per month January to December, in the base currency, and
/// the year's sales, credit and net sales (SD-BR-965).
/// </summary>
public sealed record PeriodSalesRow(PeriodSalesKey Key, IReadOnlyList<decimal> MonthSales, IReadOnlyList<decimal> MonthCredit)
{
    public decimal SalesAmt => MonthSales.Sum();

    public decimal CreditAmt => MonthCredit.Sum();

    public decimal NetAmt => SalesAmt - CreditAmt;
}

/// <summary>Period sales report: one year by month for one row basis (SD-BR-951, SD-BR-965, SD-BR-966, SD-BR-981).</summary>
public static class PeriodSalesReport
{
    /// <summary>Years the year list offers before this year: this year and the 9 before it (SD-BR-965, spec field Yyyy).</summary>
    public const int PastYears = 9;

    public const int Months = 12;

    /// <summary>SD-BR-965: the year of the query, this year when not given.</summary>
    public static int YearOf(int? yyyy, DateOnly today) => yyyy ?? today.Year;

    /// <summary>SD-BR-965: the year list, newest first: this year to 9 years before.</summary>
    public static IReadOnlyList<int> Years(DateOnly today) => [.. Enumerable.Range(0, PastYears + 1).Select(i => today.Year - i)];

    /// <summary>SD-BR-951, SD-BR-965: the document date period of a year, 1 January to 31 December.</summary>
    public static (DateOnly From, DateOnly To) Period(int year) => (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));

    /// <summary>Whether a grouping counts line amounts by item class (SD-BR-966); the others count document totals.</summary>
    public static bool ByLine(PeriodSalesGrouping grouping) =>
        grouping is PeriodSalesGrouping.Class or PeriodSalesGrouping.CustomerRegionClass or PeriodSalesGrouping.RegionClass
            or PeriodSalesGrouping.ClassRegion;

    /// <summary>
    /// SD-BR-965, SD-BR-966, SD-BR-981: the rows of a grouping, sorted by their columns in order (text ordinal, empty first). Each
    /// document counts its supply amount in the base currency at its own rate: an invoice in sales, a Credit Memo in credit (shown
    /// positive), in the month of its date. A grouping by item class splits the document's base amount over its lines in proportion
    /// to their supply amounts, the rounding rest on the largest line, so every grouping of the same year has the same totals
    /// (SD-BR-970). A document without lines with an amount counts under an empty class.
    /// </summary>
    public static IReadOnlyList<PeriodSalesRow> Summarize(
        PeriodSalesGrouping grouping, IEnumerable<PeriodSalesDocument> documents, IEnumerable<PeriodSalesLine> lines,
        string baseCurrencyCode, IAmountRounder rounder)
    {
        var linesOf = ByLine(grouping) ? lines.ToLookup(l => l.SalesInvoiceId) : null;
        var rows = new Dictionary<PeriodSalesKey, (decimal[] Sales, decimal[] Credit)>();
        foreach (var document in documents)
        {
            var amount = ExchangeRate.BaseAmount(document.ReportSupplyAmt, document.ExchangeRate, baseCurrencyCode, rounder);
            List<(string? Class, decimal Amount)> parts = linesOf is null
                ? [(null, amount)]
                : Split(amount, linesOf[document.Id].ToList(), baseCurrencyCode, rounder);
            foreach (var (itemClass, part) in parts)
            {
                var key = KeyOf(grouping, document, itemClass);
                if (!rows.TryGetValue(key, out var row))
                {
                    row = (new decimal[Months], new decimal[Months]);
                    rows.Add(key, row);
                }
                var month = document.DnDt.Month - 1;
                if (document.IsCreditMemo)
                {
                    row.Credit[month] -= part;
                }
                else
                {
                    row.Sales[month] += part;
                }
            }
        }

        return [.. rows
            .Select(r => new PeriodSalesRow(r.Key, r.Value.Sales, r.Value.Credit))
            .OrderBy(r => r, Comparer<PeriodSalesRow>.Create((a, b) => Compare(grouping, a.Key, b.Key)))];
    }

    /// <summary>The total row: the sum of the rows, month by month (SD-BR-965).</summary>
    public static PeriodSalesRow Total(IReadOnlyList<PeriodSalesRow> rows) => new(
        new PeriodSalesKey(null, null, null, null, null, null),
        [.. Enumerable.Range(0, Months).Select(m => rows.Sum(r => r.MonthSales[m]))],
        [.. Enumerable.Range(0, Months).Select(m => rows.Sum(r => r.MonthCredit[m]))]);

    // The document's base amount over its lines by item class: in proportion to the line supply amounts, the rest on the largest
    private static List<(string? Class, decimal Amount)> Split(
        decimal amount, List<PeriodSalesLine> lines, string baseCurrencyCode, IAmountRounder rounder)
    {
        var weight = lines.Sum(l => l.ReportSupplyAmt);
        if (weight == 0)
        {
            return [(null, amount)];
        }
        var parts = lines.Select(l => (Line: l, Amount: rounder.Round(amount * l.ReportSupplyAmt / weight, baseCurrencyCode))).ToList();
        var largest = parts.Select((p, i) => (p.Line, i)).OrderByDescending(x => Math.Abs(x.Line.ReportSupplyAmt)).ThenBy(x => x.i).First().i;
        parts[largest] = (parts[largest].Line, parts[largest].Amount + amount - parts.Sum(p => p.Amount));
        return [.. parts.Select(p => (Empty(p.Line.Class), p.Amount))];
    }

    private static PeriodSalesKey KeyOf(PeriodSalesGrouping grouping, PeriodSalesDocument d, string? itemClass)
    {
        var country = Empty(d.Country);
        var state = Empty(d.State);
        return grouping switch
        {
            PeriodSalesGrouping.Class => new(null, null, null, null, itemClass, null),
            PeriodSalesGrouping.CustomerRegionClass => new(d.CustomerId, d.CustomerName, country, state, itemClass, null),
            PeriodSalesGrouping.RegionClass or PeriodSalesGrouping.ClassRegion => new(null, null, country, state, itemClass, null),
            PeriodSalesGrouping.Customer => new(d.CustomerId, d.CustomerName, null, null, null, null),
            PeriodSalesGrouping.Region => new(null, null, country, state, null, null),
            PeriodSalesGrouping.Rep => new(null, null, null, null, null, Empty(d.Rep)),
            _ => throw new ArgumentOutOfRangeException(nameof(grouping), grouping, null),
        };
    }

    // The sort of the rows: the grouping's columns in order (SD-BR-966); a customer by name, then id
    private static int Compare(PeriodSalesGrouping grouping, PeriodSalesKey a, PeriodSalesKey b)
    {
        IEnumerable<int> parts = grouping switch
        {
            PeriodSalesGrouping.Class => [Text(a.Class, b.Class)],
            PeriodSalesGrouping.CustomerRegionClass =>
                [Text(a.CustomerName, b.CustomerName), Nullable.Compare(a.CustomerId, b.CustomerId), Region(a, b), Text(a.Class, b.Class)],
            PeriodSalesGrouping.RegionClass => [Region(a, b), Text(a.Class, b.Class)],
            PeriodSalesGrouping.ClassRegion => [Text(a.Class, b.Class), Region(a, b)],
            PeriodSalesGrouping.Customer => [Text(a.CustomerName, b.CustomerName), Nullable.Compare(a.CustomerId, b.CustomerId)],
            PeriodSalesGrouping.Region => [Region(a, b)],
            PeriodSalesGrouping.Rep => [Text(a.Rep, b.Rep)],
            _ => [],
        };
        return parts.FirstOrDefault(c => c != 0);
    }

    private static int Region(PeriodSalesKey a, PeriodSalesKey b)
    {
        var country = Text(a.Country, b.Country);
        return country != 0 ? country : Text(a.State, b.State);
    }

    private static int Text(string? a, string? b) => string.CompareOrdinal(a ?? string.Empty, b ?? string.Empty);

    private static string? Empty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
