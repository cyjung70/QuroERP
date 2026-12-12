using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Mm.ItemList;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>The columns of the item stock list, shared by the PDF and the sheet so both show the same values (MM-BR-653).</summary>
public static class ItemListText
{
    public const string Title = "Print.ItemList.Title";

    /// <summary>The resource keys of the columns, in the screen's order (the image view is screen only).</summary>
    public static IReadOnlyList<string> ColumnKeys { get; } =
    [
        "Print.ItemList.Unused", "Print.ItemList.ItemClass", "Print.ItemList.ItemCd", "Print.ItemList.ItemName", "Print.ItemList.OnhandQty",
        "Print.ItemList.ReorderPoint", "Print.ItemList.SoUsdPrc", "Print.ItemList.UsdPrc", "Print.ItemList.SalesQty", "Print.ItemList.Location",
        "Print.ItemList.UpcCode",
    ];

    /// <summary>The decimals of a number column, or null for a text column.</summary>
    public static int? DecimalsOf(int index, ItemListPrint print) => index switch
    {
        4 or 5 or 8 => print.QtyDecimals,
        6 or 7 => print.PriceDecimals,
        _ => null,
    };

    /// <summary>The values of a row in the order of <see cref="ColumnKeys"/>; an unused item shows "Y" in the first column.</summary>
    public static IReadOnlyList<object?> Values(ItemListRowDto r) =>
    [
            r.Unused ? "Y" : null, r.ItemClass, r.ItemCd, r.ItemName, r.OnhandQty, r.ReorderPoint, r.SoUsdPrc, r.UsdPrc, r.SalesQty, r.Location,
            r.UpcCode,
        ];

    /// <summary>The value of a condition: a resource key's text or the value as is.</summary>
    public static string? ConditionValue(ItemListCondition c, CultureInfo culture) => c.ValueIsKey && c.Value is { } key
        ? PrintText.Get(key, culture)
        : c.Value;
}

/// <summary>Item stock list: the HTML template as PDF, and the same rows as one XLSX sheet (MM-BR-653).</summary>
public sealed class ItemListDocument(IPdfRenderer pdf, IExcelWriter excel) : IItemListDocument
{
    public Task<byte[]> PdfAsync(ItemListPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);

    public byte[] Excel(ItemListPrint print, CultureInfo culture)
    {
        string T(string key) => PrintText.Get(key, culture);
        var fields = print.Conditions.Select(c => new ExcelField(T(c.LabelKey), ItemListText.ConditionValue(c, culture))).ToList();
        var columns = ItemListText.ColumnKeys.Select((key, i) => new ExcelColumn(T(key), ItemListText.DecimalsOf(i, print))).ToList();
        var rows = print.Rows.Select(ItemListText.Values).ToList();
        return excel.Write(new ExcelSheet(T(ItemListText.Title), fields, columns, rows));
    }
}
