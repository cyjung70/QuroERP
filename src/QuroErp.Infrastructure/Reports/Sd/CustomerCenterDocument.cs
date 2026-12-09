using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.CustomerCenter;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>
/// The columns of the customer center, in the screen's order (sd.report-customer-center.list), shared by the PDF and the sheet so
/// both show the same columns and values as the screen (SD-UC-046-T04).
/// </summary>
public static class CustomerCenterText
{
    public const string Title = "Print.CustomerCenter.Title";

    public const string AmtDueKey = "Print.CustomerCenter.AmtDue";

    /// <summary>The text columns after the amount, in screen order.</summary>
    public static IReadOnlyList<string> TextKeys { get; } =
    [
        "Print.CustomerCenter.Phone1", "Print.CustomerCenter.Phone2", "Print.CustomerCenter.Rep", "Print.CustomerCenter.Address",
        "Print.CustomerCenter.City", "Print.CustomerCenter.State", "Print.CustomerCenter.ZipCode", "Print.CustomerCenter.FaxNo",
        "Print.CustomerCenter.Contact",
    ];

    /// <summary>The values of the text columns, in the order of <see cref="TextKeys"/>.</summary>
    public static IReadOnlyList<string?> Texts(CustomerCenterRowDto r) =>
        [r.Phone1, r.Phone2, r.Rep, r.Address, r.City, r.State, r.ZipCode, r.FaxNo, r.Contact];
}

/// <summary>Customer center: the HTML template as PDF, and the same rows as one XLSX sheet (SD-BR-812).</summary>
public sealed class CustomerCenterDocument(IPdfRenderer pdf, IExcelWriter excel) : ICustomerCenterDocument
{
    public Task<byte[]> PdfAsync(CustomerCenterPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);

    public byte[] Excel(CustomerCenterPrint print, CultureInfo culture)
    {
        string T(string key) => PrintText.Get(key, culture);
        string ConditionValue(CustomerCenterCondition c) => c.ValueIsKey ? T(c.Value!) : c.Value!;
        var fields = print.Conditions.Select(c => new ExcelField(T(c.LabelKey), ConditionValue(c))).ToList();
        // One column shows every currency, so the amount takes the most decimals of the rows' currencies (BC-BR-421)
        var decimals = print.Rows.Count == 0 ? 2 : print.Rows.Max(r => print.DecimalsOf(r.CurrencyCode));
        List<ExcelColumn> columns =
        [
            new(T("Print.CustomerCenter.CName")),
            new(T(CustomerCenterText.AmtDueKey), decimals),
            .. CustomerCenterText.TextKeys.Select(k => new ExcelColumn(T(k))),
        ];
        var rows = print.Rows
            .Select(r => (IReadOnlyList<object?>)[r.CName, r.AmtDue, .. CustomerCenterText.Texts(r)])
            .ToList();
        return excel.Write(new ExcelSheet(T(CustomerCenterText.Title), fields, columns, rows));
    }
}
