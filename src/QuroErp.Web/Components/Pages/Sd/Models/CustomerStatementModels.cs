using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// What a row of the customer statement grids is: a customer or statement line, a statement's opening or closing balance, a
/// currency's total, or the total in the base currency.
/// </summary>
public enum CustomerStatementRowKind
{
    Row,
    Opening,
    Closing,
    CurrencyTotal,
    BaseTotal,
}

/// <summary>A row of the customer statement list grid (sd.report-customer-statement.list, SD-BR-807, SD-BR-821).</summary>
public sealed class CustomerStatementRow
{
    /// <summary>The grid key: currency and customer id, or the total's.</summary>
    public string Key { get; set; } = "";

    public CustomerStatementRowKind Kind { get; set; }

    /// <summary>Picked for the statements; only a customer row can be picked.</summary>
    public bool Selected { get; set; }

    public long CustomerId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public string CName { get; set; } = "";
    public decimal BalAmt { get; set; }

    /// <summary>The customers, then a row per currency total and the base total; totalOf and baseTotal give the totals' titles.</summary>
    public static IReadOnlyList<CustomerStatementRow> From(
        CustomerStatementReportDto report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.Rows.Select(r => new CustomerStatementRow
        {
            Key = $"{r.CurrencyCode}-{r.CustomerId.ToString(CultureInfo.InvariantCulture)}",
            Kind = CustomerStatementRowKind.Row,
            CustomerId = r.CustomerId,
            CurrencyCode = r.CurrencyCode,
            CName = r.CName,
            BalAmt = r.BalAmt,
        }),
        .. report.Rows.Count == 0 ? [] : Totals(report, totalOf, baseTotal),
    ];

    /// <summary>
    /// The customers of the statements: the picked rows, or every customer row when none is picked (SD-UC-038 step 3). A customer of
    /// two currencies is sent once.
    /// </summary>
    public static long[] CustomersOf(IEnumerable<CustomerStatementRow> rows)
    {
        var customers = rows.Where(r => r.Kind == CustomerStatementRowKind.Row).ToList();
        var picked = customers.Where(r => r.Selected).ToList();
        return [.. (picked.Count > 0 ? picked : customers).Select(r => r.CustomerId).Distinct()];
    }

    private static IEnumerable<CustomerStatementRow> Totals(
        CustomerStatementReportDto report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.CurrencyTotals.Select(t => Total(CustomerStatementRowKind.CurrencyTotal, "total-" + t.CurrencyCode, t.CurrencyCode,
            totalOf(t.CurrencyCode), t.Amounts.ClosingAmt)),
        Total(CustomerStatementRowKind.BaseTotal, "total-base", report.BaseCurrencyCode, baseTotal(report.BaseCurrencyCode),
            report.BaseTotal.ClosingAmt),
    ];

    private static CustomerStatementRow Total(CustomerStatementRowKind kind, string key, string currencyCode, string name, decimal balAmt) => new()
    {
        Key = key,
        Kind = kind,
        CurrencyCode = currencyCode,
        CName = name,
        BalAmt = balAmt,
    };
}

/// <summary>
/// The titles the statement grid shows: a line type's name, the opening and closing balance rows and the total rows.
/// </summary>
public sealed record CustomerStatementTitles(
    Func<string, string> TypeName, string Opening, string Closing, Func<string, string> TotalOf, Func<string, string> BaseTotal);

/// <summary>
/// A row of the customer statement detail grid (sd.report-customer-statement-detail.list, SD-BR-807): per statement the opening
/// balance, the lines with the running balance and the closing balance with the period amounts and its aging; then the totals.
/// </summary>
public sealed class CustomerStatementDetailRow
{
    /// <summary>The grid key: the statement's currency and customer with the line number, or the total's.</summary>
    public string Key { get; set; } = "";

    public CustomerStatementRowKind Kind { get; set; }
    public string CurrencyCode { get; set; } = "";
    public string CName { get; set; } = "";
    public DateOnly? LineDt { get; set; }
    public string? TypeName { get; set; }
    public string? TypeNo { get; set; }
    public string? DnNo { get; set; }
    public DateOnly? DueDt { get; set; }
    public decimal? InvAmt { get; set; }
    public decimal? AmtDue { get; set; }
    public decimal? RcptAmt { get; set; }
    public decimal? DcAmt { get; set; }
    public decimal? CreditAmt { get; set; }
    public decimal? PayAmt { get; set; }
    public decimal? BalAmt { get; set; }
    public string? PayMethod { get; set; }
    public string? RefNo { get; set; }
    public decimal? CurAmt { get; set; }
    public decimal? OneAmt { get; set; }
    public decimal? TwoAmt { get; set; }
    public decimal? ThreeAmt { get; set; }
    public decimal? FourAmt { get; set; }

    /// <summary>The statements one after another, then a row per currency total and the base total.</summary>
    public static IReadOnlyList<CustomerStatementDetailRow> From(CustomerStatementDetailDto report, CustomerStatementTitles titles)
    {
        var rows = new List<CustomerStatementDetailRow>();
        foreach (var s in report.Statements)
        {
            var key = $"{s.CurrencyCode}-{s.CustomerId.ToString(CultureInfo.InvariantCulture)}";
            rows.Add(new()
            {
                Key = key + "-open",
                Kind = CustomerStatementRowKind.Opening,
                CurrencyCode = s.CurrencyCode,
                CName = s.CName,
                LineDt = report.FromDt,
                TypeName = titles.Opening,
                BalAmt = s.Amounts.OpeningAmt,
            });
            rows.AddRange(s.Lines.Select((l, i) => new CustomerStatementDetailRow
            {
                Key = $"{key}-{i.ToString(CultureInfo.InvariantCulture)}",
                Kind = CustomerStatementRowKind.Row,
                CurrencyCode = s.CurrencyCode,
                CName = s.CName,
                LineDt = l.LineDt,
                TypeName = titles.TypeName(l.LineType),
                TypeNo = l.TypeNo,
                DnNo = l.DnNo,
                DueDt = l.DueDt,
                InvAmt = Shown(l.InvAmt),
                AmtDue = l.AmtDue,
                RcptAmt = Shown(l.RcptAmt),
                DcAmt = Shown(l.DcAmt),
                CreditAmt = Shown(l.CreditAmt),
                PayAmt = Shown(l.PayAmt),
                BalAmt = l.BalAmt,
                PayMethod = l.PayMethod,
                RefNo = l.RefNo,
            }));
            var closing = Amounts(key + "-close", CustomerStatementRowKind.Closing, s.CurrencyCode, s.CName, s.Amounts);
            closing.LineDt = report.ToDt;
            closing.TypeName = titles.Closing;
            closing.CurAmt = s.Aging.CurAmt;
            closing.OneAmt = s.Aging.OneAmt;
            closing.TwoAmt = s.Aging.TwoAmt;
            closing.ThreeAmt = s.Aging.ThreeAmt;
            closing.FourAmt = s.Aging.FourAmt;
            rows.Add(closing);
        }
        if (rows.Count == 0)
        {
            return rows;
        }
        rows.AddRange(report.CurrencyTotals.Select(t => Amounts(
            "total-" + t.CurrencyCode, CustomerStatementRowKind.CurrencyTotal, t.CurrencyCode, titles.TotalOf(t.CurrencyCode), t.Amounts)));
        rows.Add(Amounts("total-base", CustomerStatementRowKind.BaseTotal, report.BaseCurrencyCode,
            titles.BaseTotal(report.BaseCurrencyCode), report.BaseTotal));
        return rows;
    }

    private static decimal? Shown(decimal value) => value == 0 ? null : value;

    private static CustomerStatementDetailRow Amounts(
        string key, CustomerStatementRowKind kind, string currencyCode, string name, CustomerStatementAmountsDto a) => new()
        {
            Key = key,
            Kind = kind,
            CurrencyCode = currencyCode,
            CName = name,
            InvAmt = a.InvAmt,
            RcptAmt = a.RcptAmt,
            DcAmt = a.DcAmt,
            CreditAmt = a.CreditAmt,
            PayAmt = a.PayAmt,
            BalAmt = a.ClosingAmt,
        };
}

/// <summary>
/// The customer statement grids: amounts with the most decimals of the currencies in use, since one grid shows every currency
/// (BC-BR-421).
/// </summary>
public static class CustomerStatementGrid
{
    public static IReadOnlyList<string> AmountColumns { get; } =
    [
        "balAmt", "invAmt", "amtDue", "rcptAmt", "dcAmt", "creditAmt", "payAmt", "curAmt", "oneAmt", "twoAmt", "threeAmt", "fourAmt",
    ];

    public static GridDef Adjust(GridDef grid, int amountDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => AmountColumns.Contains(c.Id)
                ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) }
                : c),
        ],
    };
}
