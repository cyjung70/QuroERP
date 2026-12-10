using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Sd.Reports;
using Template = QuroErp.Infrastructure.Reports.Templates.Sd.CustomerStatement;

namespace QuroErp.Infrastructure.Reports.Sd;

/// <summary>The columns of the customer statement PDF (SD-BR-807).</summary>
public static class CustomerStatementText
{
    /// <summary>A statement's text columns, in order.</summary>
    public static IReadOnlyList<string> LineTextKeys { get; } =
    [
        "Print.CustomerStatement.LineDt", "Print.CustomerStatement.LineType", "Print.CustomerStatement.TypeNo",
        "Print.CustomerStatement.DnNo", "Print.CustomerStatement.DueDt",
    ];

    /// <summary>A statement's amount columns, in order, without the running balance.</summary>
    public static IReadOnlyList<string> LineAmountKeys { get; } =
    [
        "Print.CustomerStatement.InvAmt", "Print.CustomerStatement.AmtDue", "Print.CustomerStatement.RcptAmt",
        "Print.CustomerStatement.DcAmt", "Print.CustomerStatement.CreditAmt", "Print.CustomerStatement.PayAmt",
    ];

    /// <summary>The aging columns of a statement's closing balance (SD-BR-802, 30 days).</summary>
    public static IReadOnlyList<string> AgingKeys { get; } =
    [
        "Print.CustomerStatement.CurAmt", "Print.CustomerStatement.OneAmt", "Print.CustomerStatement.TwoAmt",
        "Print.CustomerStatement.ThreeAmt", "Print.CustomerStatement.FourAmt", "Print.CustomerStatement.ClosingAmt",
    ];

    /// <summary>The line type as printed.</summary>
    public static string TypeOf(string lineType, CultureInfo culture) => PrintText.Get(TypeKey(lineType), culture);

    /// <summary>The print resource key of a line type.</summary>
    public static string TypeKey(string lineType) => lineType switch
    {
        CustomerStatementLineType.CreditMemo => "Print.CustomerStatement.Type.CreditMemo",
        CustomerStatementLineType.Receipt => "Print.CustomerStatement.Type.Receipt",
        CustomerStatementLineType.CreditApplied => "Print.CustomerStatement.Type.CreditApplied",
        CustomerStatementLineType.CreditUsed => "Print.CustomerStatement.Type.CreditUsed",
        _ => "Print.CustomerStatement.Type.Invoice",
    };

    public static IReadOnlyList<string?> Texts(CustomerStatementLineDto l, CultureInfo culture) =>
        [l.LineDt.ToString("d", culture), TypeOf(l.LineType, culture), l.TypeNo, l.DnNo, l.DueDt?.ToString("d", culture)];

    /// <summary>A line's amounts; the balance due shows on a document line only.</summary>
    public static IReadOnlyList<decimal?> Amounts(CustomerStatementLineDto l) =>
        [Shown(l.InvAmt), l.AmtDue, Shown(l.RcptAmt), Shown(l.DcAmt), Shown(l.CreditAmt), Shown(l.PayAmt)];

    /// <summary>The period amounts of a statement or total, under the same columns as the lines (no balance due).</summary>
    public static IReadOnlyList<decimal?> Amounts(CustomerStatementAmountsDto a) => [a.InvAmt, null, a.RcptAmt, a.DcAmt, a.CreditAmt, a.PayAmt];

    public static IReadOnlyList<decimal> Aging(CustomerStatementDto s) =>
        [s.Aging.CurAmt, s.Aging.OneAmt, s.Aging.TwoAmt, s.Aging.ThreeAmt, s.Aging.FourAmt, s.Amounts.ClosingAmt];

    public static string Title(CustomerStatementPrint print) =>
        print.Detail ? "Print.CustomerStatement.Title.Detail" : "Print.CustomerStatement.Title";

    private static decimal? Shown(decimal value) => value == 0 ? null : value;
}

/// <summary>Customer statement report: the HTML template as PDF (SD-BR-807).</summary>
public sealed class CustomerStatementDocument(IPdfRenderer pdf) : ICustomerStatementDocument
{
    public Task<byte[]> PdfAsync(CustomerStatementPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
        pdf.RenderAsync(typeof(Template), new Dictionary<string, object?> { ["Print"] = print, ["Culture"] = culture }, paper, cancellationToken);
}
