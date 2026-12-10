using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A row of the AP status grid (mm.report-ap-status.list, MM-BR-974, MM-BR-981): a supplier invoice, a currency total or the base total.</summary>
public sealed class ApStatusRow
{
    /// <summary>The grid key: the supplier invoice id, or the total's.</summary>
    public string Key { get; set; } = "";

    public string? BucketName { get; set; }
    public DateOnly? InvoiceDt { get; set; }
    public string? InvoiceNo { get; set; }
    public string VName { get; set; } = "";
    public string? RefNo { get; set; }
    public DateOnly? DueDt { get; set; }
    public decimal? Aging { get; set; }
    public string CurrencyCode { get; set; } = "";
    public decimal TotAmt { get; set; }
    public decimal BalAmt { get; set; }

    /// <summary>
    /// The documents, then a row per currency total and the base total. bucketName gives the shown title of a bucket; totalOf and
    /// baseTotal give the totals' titles.
    /// </summary>
    public static IReadOnlyList<ApStatusRow> From(
        ApStatusReportDto report, Func<int, string> bucketName, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.Rows.Select(r => new ApStatusRow
        {
            Key = r.SupplierInvoiceId.ToString(CultureInfo.InvariantCulture),
            BucketName = bucketName(r.Bucket),
            InvoiceDt = r.InvoiceDt,
            InvoiceNo = r.InvoiceNo,
            VName = r.VName,
            RefNo = r.RefNo,
            DueDt = r.DueDt,
            Aging = r.Aging,
            CurrencyCode = r.CurrencyCode,
            TotAmt = r.TotAmt,
            BalAmt = r.BalAmt,
        }),
        .. report.Rows.Count == 0 ? [] : Totals(report, totalOf, baseTotal),
    ];

    private static IEnumerable<ApStatusRow> Totals(ApStatusReportDto report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.CurrencyTotals.Select(t => Total("total-" + t.CurrencyCode, totalOf(t.CurrencyCode), t)),
        Total("total-base", baseTotal(report.BaseCurrencyCode), report.BaseTotal),
    ];

    private static ApStatusRow Total(string key, string name, ApStatusTotalDto t) => new()
    {
        Key = key,
        VName = name,
        CurrencyCode = t.CurrencyCode,
        TotAmt = t.TotAmt,
        BalAmt = t.BalAmt,
    };
}

/// <summary>
/// The AP status grid: the bucket titles for the bucket days N (MM-BR-972), amounts with the most decimals of the currencies in use,
/// since one grid shows every currency (BC-BR-421).
/// </summary>
public static class ApStatusGrid
{
    public static IReadOnlyList<string> AmountColumns { get; } = ["totAmt", "balAmt"];

    /// <summary>MM-BR-972: the title of a bucket for N days. current and over give the words; over takes 3N.</summary>
    public static string BucketTitle(int bucket, int days, string current, Func<int, string> over) => bucket switch
    {
        0 => current,
        1 => Range(1, days),
        2 => Range(days + 1, 2 * days),
        3 => Range(2 * days + 1, 3 * days),
        _ => over(3 * days),
    };

    public static GridDef Adjust(GridDef grid, int amountDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c =>
                AmountColumns.Contains(c.Id) ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) } : c),
        ],
    };

    private static string Range(int from, int to) => string.Create(CultureInfo.InvariantCulture, $"{from}–{to}");
}
