using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>What a row of the AR aging grids is: a customer or document, a currency's total, or the total in the base currency.</summary>
public enum ArAgingRowKind
{
    Row,
    CurrencyTotal,
    BaseTotal,
}

/// <summary>A row of the AR aging grid (sd.report-ar-aging.list, SD-BR-803, SD-BR-821).</summary>
public sealed class ArAgingRow
{
    /// <summary>The grid key: currency and customer id, or the total's.</summary>
    public string Key { get; set; } = "";

    public ArAgingRowKind Kind { get; set; }
    public long CustomerId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public string CName { get; set; } = "";
    public decimal ArAmt { get; set; }
    public decimal ClosedAmt { get; set; }
    public decimal BalAmt { get; set; }
    public decimal CurAmt { get; set; }
    public decimal OneAmt { get; set; }
    public decimal TwoAmt { get; set; }
    public decimal ThreeAmt { get; set; }
    public decimal FourAmt { get; set; }

    /// <summary>
    /// The customers, then a row per currency total and the base total; totalOf and baseTotal give the totals' titles.
    /// </summary>
    public static IReadOnlyList<ArAgingRow> From(
        ArAgingReportDto<ArAgingRowDto> report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.Rows.Select(r => Of(ArAgingRowKind.Row, $"{r.CurrencyCode}-{r.CustomerId.ToString(CultureInfo.InvariantCulture)}",
            r.CustomerId, r.CurrencyCode, r.CName, r.Amounts)),
        .. report.Rows.Count == 0 ? [] : Totals(report, totalOf, baseTotal),
    ];

    private static IEnumerable<ArAgingRow> Totals(
        ArAgingReportDto<ArAgingRowDto> report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.CurrencyTotals.Select(t => Of(ArAgingRowKind.CurrencyTotal, "total-" + t.CurrencyCode, 0, t.CurrencyCode,
            totalOf(t.CurrencyCode), t.Amounts)),
        Of(ArAgingRowKind.BaseTotal, "total-base", 0, report.BaseCurrencyCode, baseTotal(report.BaseCurrencyCode), report.BaseTotal),
    ];

    private static ArAgingRow Of(ArAgingRowKind kind, string key, long customerId, string currencyCode, string name, ArAgingAmountsDto a) => new()
    {
        Key = key,
        Kind = kind,
        CustomerId = customerId,
        CurrencyCode = currencyCode,
        CName = name,
        ArAmt = a.ArAmt,
        ClosedAmt = a.ClosedAmt,
        BalAmt = a.BalAmt,
        CurAmt = a.CurAmt,
        OneAmt = a.OneAmt,
        TwoAmt = a.TwoAmt,
        ThreeAmt = a.ThreeAmt,
        FourAmt = a.FourAmt,
    };
}

/// <summary>A document row of the AR aging detail grid (sd.report-ar-aging-detail.list, SD-BR-803), or a total row.</summary>
public sealed class ArAgingDetailRow
{
    /// <summary>The grid key: the invoice id, or the total's.</summary>
    public string Key { get; set; } = "";

    public ArAgingRowKind Kind { get; set; }
    public string CurrencyCode { get; set; } = "";
    public string CName { get; set; } = "";
    public string? TypeName { get; set; }
    public DateOnly? DnDt { get; set; }
    public string? DnNo { get; set; }
    public DateOnly? DueDt { get; set; }
    public decimal? Days { get; set; }
    public decimal ArAmt { get; set; }
    public decimal ClosedAmt { get; set; }
    public decimal BalAmt { get; set; }

    /// <summary>The documents, then a row per currency total and the base total. typeName gives the shown type of an invoice type.</summary>
    public static IReadOnlyList<ArAgingDetailRow> From(
        ArAgingReportDto<ArAgingDetailRowDto> report, Func<string, string> typeName, Func<string, string> totalOf,
        Func<string, string> baseTotal) =>
    [
        .. report.Rows.Select(r => new ArAgingDetailRow
        {
            Key = r.SalesInvoiceId.ToString(CultureInfo.InvariantCulture),
            Kind = ArAgingRowKind.Row,
            CurrencyCode = r.CurrencyCode,
            CName = r.CName,
            TypeName = typeName(r.Type),
            DnDt = r.DnDt,
            DnNo = r.DnNo,
            DueDt = r.DueDt,
            Days = r.Days,
            ArAmt = r.Amounts.ArAmt,
            ClosedAmt = r.Amounts.ClosedAmt,
            BalAmt = r.Amounts.BalAmt,
        }),
        .. report.Rows.Count == 0 ? [] : Totals(report, totalOf, baseTotal),
    ];

    private static IEnumerable<ArAgingDetailRow> Totals(
        ArAgingReportDto<ArAgingDetailRowDto> report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.CurrencyTotals.Select(t => Total(ArAgingRowKind.CurrencyTotal, "total-" + t.CurrencyCode, t.CurrencyCode,
            totalOf(t.CurrencyCode), t.Amounts)),
        Total(ArAgingRowKind.BaseTotal, "total-base", report.BaseCurrencyCode, baseTotal(report.BaseCurrencyCode), report.BaseTotal),
    ];

    private static ArAgingDetailRow Total(ArAgingRowKind kind, string key, string currencyCode, string name, ArAgingAmountsDto a) => new()
    {
        Key = key,
        Kind = kind,
        CurrencyCode = currencyCode,
        CName = name,
        ArAmt = a.ArAmt,
        ClosedAmt = a.ClosedAmt,
        BalAmt = a.BalAmt,
    };
}

/// <summary>
/// The AR aging grids: the bucket columns titled for the bucket days N (SD-BR-802), amounts with the most decimals of the
/// currencies in use, since one grid shows every currency (BC-BR-421).
/// </summary>
public static class ArAgingGrid
{
    public static IReadOnlyList<string> AmountColumns { get; } =
        ["arAmt", "closedAmt", "balAmt", "curAmt", "oneAmt", "twoAmt", "threeAmt", "fourAmt"];

    public static IReadOnlyList<string> BucketColumns { get; } = ["curAmt", "oneAmt", "twoAmt", "threeAmt", "fourAmt"];

    /// <summary>SD-BR-802: the bucket titles for N days. current and over give the words; over takes 3N.</summary>
    public static IReadOnlyList<string> BucketTitles(int days, string current, Func<int, string> over) =>
    [
        current,
        Range(1, days),
        Range(days + 1, 2 * days),
        Range(2 * days + 1, 3 * days),
        over(3 * days),
    ];

    public static GridDef Adjust(GridDef grid, int amountDecimals, IReadOnlyList<string>? bucketTitles) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c =>
            {
                var column = AmountColumns.Contains(c.Id) ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) } : c;
                var bucket = BucketColumns.IndexOf(c.Id);
                return bucketTitles is not null && bucket >= 0 ? column with { Label = bucketTitles[bucket] } : column;
            }),
        ],
    };

    private static string Range(int from, int to) => string.Create(CultureInfo.InvariantCulture, $"{from}–{to}");

    private static int IndexOf(this IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == value)
            {
                return i;
            }
        }
        return -1;
    }
}
