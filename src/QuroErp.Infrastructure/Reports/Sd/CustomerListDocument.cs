using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.CustomerList;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>
/// The columns of the customer list, in the screen's order (sd.report-customer-list.list), shared by the PDF and the sheet so both
/// show the same columns and values as the screen (SD-UC-047-T03).
/// </summary>
public static class CustomerListText
{
    public const string Title = "Print.CustomerList.Title";

    public const string AmtDueKey = "Print.CustomerList.AmtDue";

    /// <summary>The text columns after the amount, in screen order.</summary>
    public static IReadOnlyList<string> TextKeys { get; } =
    [
        "Print.CustomerList.Contact", "Print.CustomerList.Phone1", "Print.CustomerList.Phone2", "Print.CustomerList.FaxNo",
        "Print.CustomerList.Addr1", "Print.CustomerList.Addr2", "Print.CustomerList.City", "Print.CustomerList.State",
        "Print.CustomerList.ZipCode", "Print.CustomerList.Rep",
    ];

    /// <summary>The values of the text columns, in the order of <see cref="TextKeys"/>.</summary>
    public static IReadOnlyList<string?> Texts(CustomerListRowDto r) =>
        [r.Contact, r.Phone1, r.Phone2, r.FaxNo, r.Addr1, r.Addr2, r.City, r.State, r.ZipCode, r.Rep];
}

/// <summary>Customer list: the HTML template as PDF, and the same rows as one XLSX sheet (SD-BR-813).</summary>
public sealed class CustomerListDocument(IPdfRenderer pdf, IExcelWriter excel) : ICustomerListDocument
{
    public Task<byte[]> PdfAsync(CustomerListPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);

    public byte[] Excel(CustomerListPrint print, CultureInfo culture)
    {
        string T(string key) => PrintText.Get(key, culture);
        string ConditionValue(CustomerListCondition c) => c.ValueIsKey ? T(c.Value!) : c.Value!;
        var fields = print.Conditions.Select(c => new ExcelField(T(c.LabelKey), ConditionValue(c))).ToList();
        // One column shows every currency, so the amount takes the most decimals of the rows' currencies (BC-BR-421)
        var decimals = print.Rows.Count == 0 ? 2 : print.Rows.Max(r => print.DecimalsOf(r.CurrencyCode));
        List<ExcelColumn> columns =
        [
            new(T("Print.CustomerList.CName")),
            new(T(CustomerListText.AmtDueKey), decimals),
            .. CustomerListText.TextKeys.Select(k => new ExcelColumn(T(k))),
        ];
        var rows = print.Rows
            .Select(r => (IReadOnlyList<object?>)[r.CName, r.AmtDue, .. CustomerListText.Texts(r)])
            .ToList();
        return excel.Write(new ExcelSheet(T(CustomerListText.Title), fields, columns, rows));
    }
}
