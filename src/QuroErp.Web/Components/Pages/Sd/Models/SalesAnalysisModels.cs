using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>The groupings of the sales analysis screen; each has a summary and, where the legacy report had one, a detail.</summary>
public enum SalesAnalysisGroup
{
    Customer,
    Item,
    Item2,
    ItemCustomer,
    Rep,
    Class,
}

/// <summary>
/// A row of every sales analysis grid (sd.report-sales-by-*.list): each view's definition shows only its own columns. Texts that
/// depend on the language (document type, no sales rep, no class, subtotal) are set by the page.
/// </summary>
public sealed class SalesAnalysisRow
{
    /// <summary>The grid key: the row's position.</summary>
    public string Key { get; set; } = "";

    public long? CustomerId { get; set; }
    public long? ItemId { get; set; }
    public string? CName { get; set; }
    public string? Type { get; set; }
    public string? Rep { get; set; }
    public DateOnly? DnDt { get; set; }
    public string? DnNo { get; set; }
    public decimal? Amount { get; set; }
    public decimal? RunningAmt { get; set; }
    public string? ItemClass { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public string? Inactive { get; set; }
    public decimal? OnhandQty { get; set; }
    public decimal? SoQty { get; set; }
    public decimal? SoAmt { get; set; }
    public decimal? SalesQty { get; set; }
    public decimal? SalesAmt { get; set; }
    public decimal? DiffQty { get; set; }
    public decimal? DiffAmt { get; set; }
    public decimal? Qty { get; set; }
    public decimal? Price { get; set; }
    public string? CurrencyCode { get; set; }
    public decimal? TotalSales { get; set; }
    public decimal? TotalCredit { get; set; }
    public decimal? TotalActual { get; set; }
    public decimal? Month1Sales { get; set; }
    public decimal? Month1Credit { get; set; }
    public decimal? Month2Sales { get; set; }
    public decimal? Month2Credit { get; set; }
    public decimal? Month3Sales { get; set; }
    public decimal? Month3Credit { get; set; }
    public decimal? Month4Sales { get; set; }
    public decimal? Month4Credit { get; set; }
    public decimal? Month5Sales { get; set; }
    public decimal? Month5Credit { get; set; }
    public decimal? Month6Sales { get; set; }
    public decimal? Month6Credit { get; set; }
    public decimal? Month7Sales { get; set; }
    public decimal? Month7Credit { get; set; }
    public decimal? Month8Sales { get; set; }
    public decimal? Month8Credit { get; set; }
    public decimal? Month9Sales { get; set; }
    public decimal? Month9Credit { get; set; }
    public decimal? Month10Sales { get; set; }
    public decimal? Month10Credit { get; set; }
    public decimal? Month11Sales { get; set; }
    public decimal? Month11Credit { get; set; }
    public decimal? Month12Sales { get; set; }
    public decimal? Month12Credit { get; set; }

    private static string KeyOf(int index) => index.ToString(CultureInfo.InvariantCulture);

    public static SalesAnalysisRow From(SalesByCustomerRowDto r, int i, Func<string, string> type) => new()
    {
        Key = KeyOf(i),
        CustomerId = r.CustomerId,
        CName = r.CName,
        Amount = r.Amount,
        Type = type(r.Type),
        Rep = r.Rep,
    };

    public static SalesAnalysisRow From(SalesByCustomerDetailRowDto r, int i, Func<string, string> type) => new()
    {
        Key = KeyOf(i),
        CustomerId = r.CustomerId,
        CName = r.CName,
        DnDt = r.DnDt,
        DnNo = r.DnNo,
        Type = type(r.Type),
        Amount = r.Amount,
        RunningAmt = r.RunningAmt,
    };

    public static SalesAnalysisRow From(SalesByItemRowDto r, int i, string? noClass) => new()
    {
        Key = KeyOf(i),
        ItemClass = r.ItemClass ?? noClass,
        SoQty = r.SoQty,
        SoAmt = r.SoAmt,
        SalesQty = r.SalesQty,
        SalesAmt = r.SalesAmt,
        DiffQty = r.DiffQty,
        DiffAmt = r.DiffAmt,
    };

    public static SalesAnalysisRow From(SalesByItem2RowDto r, int i, string inactiveMark) => new()
    {
        Key = KeyOf(i),
        ItemId = r.ItemId,
        ItemClass = r.ItemClass,
        Inactive = r.Inactive ? inactiveMark : null,
        ItemCd = r.ItemCd,
        ItemName = r.ItemName,
        OnhandQty = r.OnhandQty,
        SalesQty = r.SalesQty,
        SalesAmt = r.SalesAmt,
    };

    public static SalesAnalysisRow From(SalesByItemCustomerRowDto r, int i) => new()
    {
        Key = KeyOf(i),
        ItemClass = r.ItemClass,
        ItemCd = r.ItemCd,
        ItemName = r.ItemName,
        Qty = r.Qty,
        Amount = r.Amount,
        CName = r.CName,
        DnDt = r.DnDt,
        DnNo = r.DnNo,
    };

    public static SalesAnalysisRow From(SalesByItemDetailRowDto r, int i) => new()
    {
        Key = KeyOf(i),
        ItemClass = r.ItemClass,
        ItemCd = r.ItemCd,
        DnDt = r.DnDt,
        DnNo = r.DnNo,
        CName = r.CName,
        Qty = r.Qty,
        Price = r.Price,
        CurrencyCode = r.CurrencyCode,
        Amount = r.Amount,
    };

    public static SalesAnalysisRow From(SalesByRepRowDto r, int i, string noRep) => new() { Key = KeyOf(i), Rep = r.Rep ?? noRep, Amount = r.Amount };

    /// <summary>A subtotal row shows the subtotal text in the customer column and the sales rep's total amount.</summary>
    public static SalesAnalysisRow From(SalesByRepDetailRowDto r, int i, string noRep, string subtotal) => new()
    {
        Key = KeyOf(i),
        Rep = r.Rep ?? noRep,
        CName = r.Subtotal ? subtotal : r.CName,
        DnNo = r.DnNo,
        DnDt = r.DnDt,
        Amount = r.Amount,
    };

    public static SalesAnalysisRow From(SalesByClassRowDto r, int i, string? noClass)
    {
        var row = new SalesAnalysisRow
        {
            Key = KeyOf(i),
            ItemClass = r.ItemClass ?? noClass,
            TotalSales = r.TotalSales,
            TotalCredit = r.TotalCredit,
            TotalActual = r.TotalActual,
        };
        for (var m = 1; m <= 12 && m <= r.Sales.Count && m <= r.Credit.Count; m++)
        {
            typeof(SalesAnalysisRow).GetProperty($"Month{m}Sales")!.SetValue(row, r.Sales[m - 1]);
            typeof(SalesAnalysisRow).GetProperty($"Month{m}Credit")!.SetValue(row, r.Credit[m - 1]);
        }
        return row;
    }
}

/// <summary>
/// The number formats of the sales analysis grids: quantities with the SD qty decimals, the price with the SD unit price decimals,
/// amounts with the base currency's decimals (BC-BR-421 to BC-BR-423).
/// </summary>
public static class SalesAnalysisGrid
{
    public static IReadOnlyList<string> QtyColumns { get; } = ["onhandQty", "soQty", "salesQty", "diffQty", "qty"];

    public const string PriceColumn = "price";

    public static GridDef Adjust(GridDef grid, SalesOrderDecimals decimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c =>
                QtyColumns.Contains(c.Id) ? c with { Fmt = N(decimals.Qty) }
                : c.Id == PriceColumn ? c with { Fmt = N(decimals.Price) }
                : IsAmount(c.Id) ? c with { Fmt = N(decimals.BaseAmount) }
                : c),
        ],
    };

    /// <summary>The amount columns: amount, running total, the order, sales and difference amounts, the year totals and months.</summary>
    public static bool IsAmount(string id) =>
        id is "amount" or "runningAmt" || id.EndsWith("Amt", StringComparison.Ordinal)
        || id.StartsWith("total", StringComparison.Ordinal) || id.StartsWith("month", StringComparison.Ordinal);

    private static string N(int decimals) => "N" + decimals.ToString(CultureInfo.InvariantCulture);
}
