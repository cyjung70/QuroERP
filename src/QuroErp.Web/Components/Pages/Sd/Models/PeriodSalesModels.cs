using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// A row of the period sales grid (sd.report-period-sales-by-class.list, SD-BR-965, SD-BR-966): the text columns of the row basis,
/// the year's sales, credit and net sales, then sales and credit for each month.
/// </summary>
public sealed class PeriodSalesRow
{
    /// <summary>The grid key: the row's place in the list.</summary>
    public string Key { get; set; } = "";

    public string? CName { get; set; }
    public string? Country { get; set; }
    public string? State { get; set; }
    public string? ItemClass { get; set; }
    public string? RepName { get; set; }
    public decimal SalesAmt { get; set; }
    public decimal CreditAmt { get; set; }
    public decimal NetAmt { get; set; }
    public decimal M01SalesAmt { get; set; }
    public decimal M01CreditAmt { get; set; }
    public decimal M02SalesAmt { get; set; }
    public decimal M02CreditAmt { get; set; }
    public decimal M03SalesAmt { get; set; }
    public decimal M03CreditAmt { get; set; }
    public decimal M04SalesAmt { get; set; }
    public decimal M04CreditAmt { get; set; }
    public decimal M05SalesAmt { get; set; }
    public decimal M05CreditAmt { get; set; }
    public decimal M06SalesAmt { get; set; }
    public decimal M06CreditAmt { get; set; }
    public decimal M07SalesAmt { get; set; }
    public decimal M07CreditAmt { get; set; }
    public decimal M08SalesAmt { get; set; }
    public decimal M08CreditAmt { get; set; }
    public decimal M09SalesAmt { get; set; }
    public decimal M09CreditAmt { get; set; }
    public decimal M10SalesAmt { get; set; }
    public decimal M10CreditAmt { get; set; }
    public decimal M11SalesAmt { get; set; }
    public decimal M11CreditAmt { get; set; }
    public decimal M12SalesAmt { get; set; }
    public decimal M12CreditAmt { get; set; }

    /// <summary>A row of the API; the "no rep" row shows noRep as its rep.</summary>
    public static PeriodSalesRow From(PeriodSalesRowDto row, PeriodSalesView view, int index, string noRep)
    {
        decimal S(int m) => row.MonthSalesAmts.Count > m ? row.MonthSalesAmts[m] : 0m;
        decimal C(int m) => row.MonthCreditAmts.Count > m ? row.MonthCreditAmts[m] : 0m;
        return new()
        {
            Key = index.ToString(CultureInfo.InvariantCulture),
            CName = PeriodSalesColumns.Text(row, PeriodSalesColumn.Customer, view),
            Country = PeriodSalesColumns.Text(row, PeriodSalesColumn.Country, view),
            State = PeriodSalesColumns.Text(row, PeriodSalesColumn.State, view),
            ItemClass = PeriodSalesColumns.Text(row, PeriodSalesColumn.Class, view),
            RepName = view == PeriodSalesView.Rep ? row.Rep ?? noRep : null,
            SalesAmt = row.SalesAmt,
            CreditAmt = row.CreditAmt,
            NetAmt = row.NetAmt,
            M01SalesAmt = S(0),
            M01CreditAmt = C(0),
            M02SalesAmt = S(1),
            M02CreditAmt = C(1),
            M03SalesAmt = S(2),
            M03CreditAmt = C(2),
            M04SalesAmt = S(3),
            M04CreditAmt = C(3),
            M05SalesAmt = S(4),
            M05CreditAmt = C(4),
            M06SalesAmt = S(5),
            M06CreditAmt = C(5),
            M07SalesAmt = S(6),
            M07CreditAmt = C(6),
            M08SalesAmt = S(7),
            M08CreditAmt = C(7),
            M09SalesAmt = S(8),
            M09CreditAmt = C(8),
            M10SalesAmt = S(9),
            M10CreditAmt = C(9),
            M11SalesAmt = S(10),
            M11CreditAmt = C(10),
            M12SalesAmt = S(11),
            M12CreditAmt = C(11),
        };
    }
}

/// <summary>
/// The period sales grid of a row basis: its text columns first in the row basis's order (SD-BR-966), the others hidden, and the
/// amounts with the base currency's decimals (BC-BR-421).
/// </summary>
public static class PeriodSalesGrid
{
    /// <summary>The grid column of each text column.</summary>
    public static string ColumnOf(PeriodSalesColumn column) => column switch
    {
        PeriodSalesColumn.Customer => "cName",
        PeriodSalesColumn.Country => "country",
        PeriodSalesColumn.State => "state",
        PeriodSalesColumn.Class => "itemClass",
        PeriodSalesColumn.Rep => "repName",
        _ => throw new ArgumentOutOfRangeException(nameof(column), column, null),
    };

    private static readonly string[] TextColumns = [.. Enum.GetValues<PeriodSalesColumn>().Select(ColumnOf)];

    public static GridDef Adjust(GridDef grid, PeriodSalesView view, int amountDecimals)
    {
        var shown = PeriodSalesColumns.Of(view).Select(ColumnOf).ToList();
        var texts = grid.Columns.Where(c => TextColumns.Contains(c.Id))
            .OrderBy(c => shown.IndexOf(c.Id) is var i && i >= 0 ? i : int.MaxValue)
            .Select(c => c with { Hidden = !shown.Contains(c.Id) });
        var amounts = grid.Columns.Where(c => !TextColumns.Contains(c.Id))
            .Select(c => c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) });
        return grid with { Columns = [.. texts, .. amounts] };
    }
}
