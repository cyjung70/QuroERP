using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Mm.InventoryStatement;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>The columns of the inventory statement, shared by the PDF and the sheet so both show the same values.</summary>
public static class InventoryStatementText
{
    /// <summary>The resource keys of the number columns, in order.</summary>
    public static IReadOnlyList<string> NumberKeys { get; } =
    [
        "Print.InventoryStatement.CarryOverQty", "Print.InventoryStatement.PurchaseQty", "Print.InventoryStatement.SalesQty",
        "Print.InventoryStatement.DiffQty", "Print.InventoryStatement.OnhandQty", "Print.InventoryStatement.FobAmt",
        "Print.InventoryStatement.StockAmt", "Print.InventoryStatement.SalesAmt",
    ];

    /// <summary>The number values of a row in the order of <see cref="NumberKeys"/>.</summary>
    public static IReadOnlyList<decimal> Numbers(InventoryStatementRowDto r) =>
        [r.CarryOverQty, r.PurchaseQty, r.SalesQty, r.DiffQty, r.OnhandQty, r.FobAmt, r.StockAmt, r.SalesAmt];

    /// <summary>The sum of each number column.</summary>
    public static IReadOnlyList<decimal> Totals(IReadOnlyList<InventoryStatementRowDto> rows) =>
        [.. Enumerable.Range(0, NumberKeys.Count).Select(i => rows.Sum(r => Numbers(r)[i]))];

    /// <summary>The decimals of each number column: five qty columns, then three amounts.</summary>
    public static int DecimalsOf(int index, InventoryStatementPrint print) => index < 5 ? print.QtyDecimals : print.AmountDecimals;

    public static string Title(InventoryStatementPrint print) =>
        print.Detail ? "Print.InventoryStatement.Title.Detail" : "Print.InventoryStatement.Title";
}

/// <summary>Inventory statement: the HTML template as PDF, and the same rows as one XLSX sheet.</summary>
public sealed class InventoryStatementDocument(IPdfRenderer pdf, IExcelWriter excel) : IInventoryStatementDocument
{
    public Task<byte[]> PdfAsync(InventoryStatementPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);

    public byte[] Excel(InventoryStatementPrint print, CultureInfo culture)
    {
        string T(string key) => PrintText.Get(key, culture);
        var fields = print.Conditions.Select(c => new ExcelField(T(c.LabelKey), c.Value)).ToList();
        var columns = new List<ExcelColumn> { new(T("Print.InventoryStatement.ItemClass")) };
        if (print.Detail)
        {
            columns.Add(new(T("Print.InventoryStatement.ItemCd")));
            columns.Add(new(T("Print.InventoryStatement.ItemName")));
        }
        columns.AddRange(InventoryStatementText.NumberKeys.Select((key, i) => new ExcelColumn(T(key), InventoryStatementText.DecimalsOf(i, print))));

        var rows = print.Rows.Select(r =>
        {
            var row = new List<object?> { r.ItemClass };
            if (print.Detail)
            {
                row.Add(r.ItemCd);
                row.Add(r.ItemName);
            }
            row.AddRange(InventoryStatementText.Numbers(r).Cast<object?>());
            return (IReadOnlyList<object?>)row;
        }).ToList();
        if (print.Rows.Count > 0)
        {
            var total = new List<object?> { T("Print.InventoryStatement.Total") };
            if (print.Detail)
            {
                total.Add(null);
                total.Add(null);
            }
            total.AddRange(InventoryStatementText.Totals(print.Rows).Cast<object?>());
            rows.Add(total);
        }
        return excel.Write(new ExcelSheet(T(InventoryStatementText.Title(print)), fields, columns, rows));
    }
}
