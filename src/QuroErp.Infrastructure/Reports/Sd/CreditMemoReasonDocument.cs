using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.CreditMemoReason;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The columns of the Credit Memo reason report, shared by the PDF and the sheet so both show the same values.</summary>
public static class CreditMemoReasonText
{
    public const string Title = "Print.CreditMemoReason.Title";

    /// <summary>The reason count columns, in reason order (SD-BR-208).</summary>
    public static IReadOnlyList<string> ReasonKeys { get; } =
    [
        "Print.CreditMemoReason.CmReason01", "Print.CreditMemoReason.CmReason02", "Print.CreditMemoReason.CmReason03",
        "Print.CreditMemoReason.CmReason04", "Print.CreditMemoReason.CmReason05", "Print.CreditMemoReason.CmReason06",
        "Print.CreditMemoReason.CmReason07", "Print.CreditMemoReason.CmReason08",
    ];

    public static IReadOnlyList<int> Counts(CreditMemoReasonRowDto r) =>
        [r.CmReason01, r.CmReason02, r.CmReason03, r.CmReason04, r.CmReason05, r.CmReason06, r.CmReason07, r.CmReason08];

    /// <summary>The total row's counts, in reason order (SD-BR-964).</summary>
    public static IReadOnlyList<int> CountTotals(IReadOnlyList<CreditMemoReasonRowDto> rows) =>
        [.. Enumerable.Range(0, ReasonKeys.Count).Select(i => rows.Sum(r => Counts(r)[i]))];
}

/// <summary>Credit Memo reason report: the HTML template as PDF, and the same rows as one XLSX sheet (SD-BR-969).</summary>
public sealed class CreditMemoReasonDocument(IPdfRenderer pdf, IExcelWriter excel) : ICreditMemoReasonDocument
{
    public Task<byte[]> PdfAsync(CreditMemoReasonPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);

    public byte[] Excel(CreditMemoReasonPrint print, CultureInfo culture)
    {
        string T(string key) => PrintText.Get(key, culture);
        var fields = print.Conditions.Select(c => new ExcelField(T(c.LabelKey), c.Value)).ToList();
        List<ExcelColumn> columns =
        [
            new(T("Print.CreditMemoReason.CName")),
            .. CreditMemoReasonText.ReasonKeys.Select(k => new ExcelColumn(T(k), 0)),
            new(T("Print.CreditMemoReason.CmAmt"), print.AmountDecimals),
        ];
        var rows = print.Rows
            .Select(r => (IReadOnlyList<object?>)[r.CName, .. CreditMemoReasonText.Counts(r).Cast<object?>(), r.CmAmt])
            .ToList();
        if (print.Rows.Count > 0)
        {
            rows.Add(
            [
                T("Print.CreditMemoReason.Total"), .. CreditMemoReasonText.CountTotals(print.Rows).Cast<object?>(), print.Rows.Sum(r => r.CmAmt),
            ]);
        }
        return excel.Write(new ExcelSheet(T(CreditMemoReasonText.Title), fields, columns, rows));
    }
}
