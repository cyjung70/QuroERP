using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// A row of the Sales Tax grid (sd.report-sales-tax.list, SD-BR-982): a state, tax area and exemption certificate with the taxable
/// sales, exempt sales and tax, or the total.
/// </summary>
public sealed class SalesTaxRow
{
    /// <summary>The grid key: the row's position, or the total's.</summary>
    public string Key { get; set; } = "";

    public bool IsTotal { get; set; }
    public string StateCode { get; set; } = "";
    public string? TaxAreaCode { get; set; }
    public string? TaxAreaName { get; set; }
    public string? TaxExemptionCertNo { get; set; }
    public decimal TaxableAmt { get; set; }
    public decimal ExemptAmt { get; set; }
    public decimal TaxAmt { get; set; }

    /// <summary>The rows, then the total row titled total.</summary>
    public static IReadOnlyList<SalesTaxRow> From(SalesTaxReportDto report, string total) =>
    [
        .. report.Rows.Select((r, i) => new SalesTaxRow
        {
            Key = i.ToString(CultureInfo.InvariantCulture),
            StateCode = r.StateCode,
            TaxAreaCode = r.TaxAreaCode,
            TaxAreaName = r.TaxAreaName,
            TaxExemptionCertNo = r.TaxExemptionCertNo,
            TaxableAmt = r.TaxableAmt,
            ExemptAmt = r.ExemptAmt,
            TaxAmt = r.TaxAmt,
        }),
        .. report.Rows.Count == 0
            ? []
            : new[]
            {
                new SalesTaxRow
                {
                    Key = "total",
                    IsTotal = true,
                    StateCode = total,
                    TaxableAmt = report.Total.TaxableAmt,
                    ExemptAmt = report.Total.ExemptAmt,
                    TaxAmt = report.Total.TaxAmt,
                },
            },
    ];
}

/// <summary>The Sales Tax grid: amounts with the base currency's decimals (BC-BR-421).</summary>
public static class SalesTaxGrid
{
    public static IReadOnlyList<string> AmountColumns { get; } = ["taxableAmt", "exemptAmt", "taxAmt"];

    public static GridDef Adjust(GridDef grid, int amountDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => AmountColumns.Contains(c.Id)
                ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) }
                : c),
        ],
    };
}
