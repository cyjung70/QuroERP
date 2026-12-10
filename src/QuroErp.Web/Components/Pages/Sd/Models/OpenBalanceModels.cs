using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// A row of the open balance grid (sd.report-open-balance.list, SD-BR-809): an invoice or Credit Memo with a current balance, a
/// currency's total or the total in the base currency (SD-BR-821). A total row has no type, date or number; its title is in DnNo.
/// </summary>
public sealed class OpenBalanceRow
{
    /// <summary>The grid key: the invoice id, or the total's.</summary>
    public string Key { get; set; } = "";

    public bool IsTotal { get; set; }
    public string CurrencyCode { get; set; } = "";
    public string? TypeName { get; set; }
    public DateOnly? DnDt { get; set; }
    public string? DnNo { get; set; }
    public decimal TotAmt { get; set; }
    public decimal PayAmt { get; set; }
    public decimal BalAmt { get; set; }
    public decimal DcAmt { get; set; }
    public decimal CreditAmt { get; set; }

    /// <summary>
    /// The documents, then a row per currency total and the base total. typeName gives the shown type of an invoice type; totalOf
    /// and baseTotal give the totals' titles.
    /// </summary>
    public static IReadOnlyList<OpenBalanceRow> From(
        OpenBalanceReportDto report, Func<string, string> typeName, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.Rows.Select(r => Of(r.SalesInvoiceId.ToString(CultureInfo.InvariantCulture), false, r.CurrencyCode, typeName(r.Type),
            r.DnDt, r.DnNo, r.Amounts)),
        .. report.Rows.Count == 0 ? [] : Totals(report, totalOf, baseTotal),
    ];

    private static IEnumerable<OpenBalanceRow> Totals(
        OpenBalanceReportDto report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.CurrencyTotals.Select(t => Of("total-" + t.CurrencyCode, true, t.CurrencyCode, null, null, totalOf(t.CurrencyCode), t.Amounts)),
        Of("total-base", true, report.BaseCurrencyCode, null, null, baseTotal(report.BaseCurrencyCode), report.BaseTotal),
    ];

    private static OpenBalanceRow Of(
        string key, bool total, string currencyCode, string? typeName, DateOnly? dnDt, string? dnNo, OpenBalanceAmountsDto a) => new()
        {
            Key = key,
            IsTotal = total,
            CurrencyCode = currencyCode,
            TypeName = typeName,
            DnDt = dnDt,
            DnNo = dnNo,
            TotAmt = a.TotAmt,
            PayAmt = a.PayAmt,
            BalAmt = a.BalAmt,
            DcAmt = a.DcAmt,
            CreditAmt = a.CreditAmt,
        };
}

/// <summary>The open balance grid: amounts with the most decimals of the currencies in use, since one grid shows every currency (BC-BR-421).</summary>
public static class OpenBalanceGrid
{
    public static IReadOnlyList<string> AmountColumns { get; } = ["totAmt", "payAmt", "balAmt", "dcAmt", "creditAmt"];

    public static GridDef Adjust(GridDef grid, int amountDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => AmountColumns.Contains(c.Id) ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) } : c),
        ],
    };
}
