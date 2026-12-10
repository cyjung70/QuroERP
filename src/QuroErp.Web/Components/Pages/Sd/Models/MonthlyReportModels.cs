using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// A row of the monthly report grid (sd.report-monthly.list, SD-BR-811): an item with this year, the month before last, last month
/// and this month in the base currency.
/// </summary>
public sealed class MonthlyReportRow
{
    /// <summary>The grid key: the item.</summary>
    public string Key { get; set; } = "";

    public string Category { get; set; } = "";
    public decimal ThisYear { get; set; }
    public decimal M2Month { get; set; }
    public decimal PrevMonth { get; set; }
    public decimal ThisMonth { get; set; }

    /// <summary>The report's rows in its order; itemName gives the shown name of an item.</summary>
    public static IReadOnlyList<MonthlyReportRow> From(MonthlyReportDto report, Func<string, string> itemName) =>
    [
        .. report.Rows.Select(r => new MonthlyReportRow
        {
            Key = r.Item,
            Category = itemName(r.Item),
            ThisYear = r.ThisYear,
            M2Month = r.M2Month,
            PrevMonth = r.PrevMonth,
            ThisMonth = r.ThisMonth,
        }),
    ];

    /// <summary>The resource key of an item's name.</summary>
    public static string ItemKey(string item) => "Sd.MonthlyReport.Item." + item;
}

/// <summary>The monthly report grid: amounts with the decimals of the base currency (BC-BR-421).</summary>
public static class MonthlyReportGrid
{
    public static IReadOnlyList<string> AmountColumns { get; } = ["thisYear", "m2Month", "prevMonth", "thisMonth"];

    public static GridDef Adjust(GridDef grid, int amountDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => AmountColumns.Contains(c.Id) ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) } : c),
        ],
    };
}
