using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;
using Template = QuroErp.Infrastructure.Reports.Templates.Mm.InventoryAging;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>The columns of the inventory aging report PDF (MM-BR-655, MM-BR-656).</summary>
public static class InventoryAgingText
{
    /// <summary>The term qty of a row: 1~N to 4N+1~5N, then over 5N.</summary>
    public static IReadOnlyList<decimal> Terms(InventoryAgingRowDto r) =>
        [r.Term1Qty, r.Term2Qty, r.Term3Qty, r.Term4Qty, r.Term5Qty, r.Term6Qty];

    /// <summary>The sum of each term column.</summary>
    public static IReadOnlyList<decimal> Totals(IReadOnlyList<InventoryAgingRowDto> rows) =>
        [.. Enumerable.Range(0, InventoryAgingRules.TermCount).Select(i => rows.Sum(r => Terms(r)[i]))];

    /// <summary>MM-BR-655: the term column titles for the print's term days.</summary>
    public static IReadOnlyList<string> TermTitles(InventoryAgingPrint print) => InventoryAgingTerms.Titles(print.Terms);

    public static string Title(InventoryAgingPrint print) => print.Detail ? "Print.InventoryAging.Title.Detail" : "Print.InventoryAging.Title";
}

/// <summary>Inventory aging report: the HTML template as PDF.</summary>
public sealed class InventoryAgingDocument(IPdfRenderer pdf) : IInventoryAgingDocument
{
    public Task<byte[]> PdfAsync(InventoryAgingPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
