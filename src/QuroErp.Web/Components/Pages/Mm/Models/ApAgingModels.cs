using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A row of the AP aging grid (mm.report-ap-aging.list, MM-BR-973, MM-BR-981): a vendor, a currency total or the base total.</summary>
public sealed class ApAgingRow
{
    /// <summary>The grid key: currency and vendor id, or the total's.</summary>
    public string Key { get; set; } = "";

    public long VendorId { get; set; }
    public string VName { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal ApAmt { get; set; }
    public decimal ClosedAmt { get; set; }
    public decimal BalAmt { get; set; }
    public decimal CurAmt { get; set; }
    public decimal OneAmt { get; set; }
    public decimal TwoAmt { get; set; }
    public decimal ThreeAmt { get; set; }
    public decimal FourAmt { get; set; }

    /// <summary>The vendors, then a row per currency total and the base total; totalOf and baseTotal give the totals' titles.</summary>
    public static IReadOnlyList<ApAgingRow> From(ApAgingReportDto report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.Rows.Select(r => Of($"{r.CurrencyCode}-{r.VendorId.ToString(CultureInfo.InvariantCulture)}", r.VendorId, r.CurrencyCode,
            r.VName, r.Amounts)),
        .. report.Rows.Count == 0 ? [] : Totals(report, totalOf, baseTotal),
    ];

    private static IEnumerable<ApAgingRow> Totals(ApAgingReportDto report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.CurrencyTotals.Select(t => Of("total-" + t.CurrencyCode, 0, t.CurrencyCode, totalOf(t.CurrencyCode), t.Amounts)),
        Of("total-base", 0, report.BaseCurrencyCode, baseTotal(report.BaseCurrencyCode), report.BaseTotal),
    ];

    private static ApAgingRow Of(string key, long vendorId, string currencyCode, string name, ApAgingAmountsDto a) => new()
    {
        Key = key,
        VendorId = vendorId,
        CurrencyCode = currencyCode,
        VName = name,
        ApAmt = a.ApAmt,
        ClosedAmt = a.ClosedAmt,
        BalAmt = a.BalAmt,
        CurAmt = a.CurAmt,
        OneAmt = a.OneAmt,
        TwoAmt = a.TwoAmt,
        ThreeAmt = a.ThreeAmt,
        FourAmt = a.FourAmt,
    };
}

/// <summary>
/// The AP aging grid: the bucket columns titled for the bucket days N (MM-BR-972), amounts with the most decimals of the currencies
/// in use, since one grid shows every currency (BC-BR-421).
/// </summary>
public static class ApAgingGrid
{
    public static IReadOnlyList<string> AmountColumns { get; } =
        ["apAmt", "closedAmt", "balAmt", "curAmt", "oneAmt", "twoAmt", "threeAmt", "fourAmt"];

    public static IReadOnlyList<string> BucketColumns { get; } = ["curAmt", "oneAmt", "twoAmt", "threeAmt", "fourAmt"];

    /// <summary>MM-BR-972: the bucket titles for N days. current and over give the words; over takes 3N.</summary>
    public static IReadOnlyList<string> BucketTitles(int days, string current, Func<int, string> over) =>
    [
        current,
        Range(1, days),
        Range(days + 1, 2 * days),
        Range(2 * days + 1, 3 * days),
        over(3 * days),
    ];

    public static GridDef Adjust(GridDef grid, int amountDecimals, IReadOnlyList<string> bucketTitles) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c =>
            {
                var column = AmountColumns.Contains(c.Id) ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) } : c;
                var bucket = BucketColumns.ToList().IndexOf(c.Id);
                return bucket >= 0 ? column with { Label = bucketTitles[bucket] } : column;
            }),
        ],
    };

    private static string Range(int from, int to) => string.Create(CultureInfo.InvariantCulture, $"{from}–{to}");
}
