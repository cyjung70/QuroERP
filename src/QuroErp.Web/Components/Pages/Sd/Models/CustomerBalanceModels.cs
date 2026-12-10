using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>What a row of the customer balance grids is: a customer or document, a currency's total, or the total in the base currency.</summary>
public enum CustomerBalanceRowKind
{
    Row,
    CurrencyTotal,
    BaseTotal,
}

/// <summary>A row of the customer balance grid (sd.report-customer-balance.list, SD-BR-805, SD-BR-821).</summary>
public sealed class CustomerBalanceRow
{
    /// <summary>The grid key: currency and customer id, or the total's.</summary>
    public string Key { get; set; } = "";

    public CustomerBalanceRowKind Kind { get; set; }

    /// <summary>Picked for the detail; only a customer row can be picked.</summary>
    public bool Selected { get; set; }

    public long CustomerId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public string CName { get; set; } = "";
    public decimal BalAmt { get; set; }

    /// <summary>The customers, then a row per currency total and the base total; totalOf and baseTotal give the totals' titles.</summary>
    public static IReadOnlyList<CustomerBalanceRow> From(
        CustomerBalanceReportDto<CustomerBalanceRowDto> report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.Rows.Select(r => new CustomerBalanceRow
        {
            Key = $"{r.CurrencyCode}-{r.CustomerId.ToString(CultureInfo.InvariantCulture)}",
            Kind = CustomerBalanceRowKind.Row,
            CustomerId = r.CustomerId,
            CurrencyCode = r.CurrencyCode,
            CName = r.CName,
            BalAmt = r.Amounts.BalAmt,
        }),
        .. report.Rows.Count == 0 ? [] : Totals(report, totalOf, baseTotal),
    ];

    /// <summary>
    /// The customers of the detail: the picked rows, or every customer row when none is picked (SD-UC-035 step 3). A customer of two
    /// currencies is sent once.
    /// </summary>
    public static long[] CustomersOf(IEnumerable<CustomerBalanceRow> rows)
    {
        var customers = rows.Where(r => r.Kind == CustomerBalanceRowKind.Row).ToList();
        var picked = customers.Where(r => r.Selected).ToList();
        return [.. (picked.Count > 0 ? picked : customers).Select(r => r.CustomerId).Distinct()];
    }

    private static IEnumerable<CustomerBalanceRow> Totals(
        CustomerBalanceReportDto<CustomerBalanceRowDto> report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.CurrencyTotals.Select(t => Total(CustomerBalanceRowKind.CurrencyTotal, "total-" + t.CurrencyCode, t.CurrencyCode,
            totalOf(t.CurrencyCode), t.Amounts.BalAmt)),
        Total(CustomerBalanceRowKind.BaseTotal, "total-base", report.BaseCurrencyCode, baseTotal(report.BaseCurrencyCode),
            report.BaseTotal.BalAmt),
    ];

    private static CustomerBalanceRow Total(CustomerBalanceRowKind kind, string key, string currencyCode, string name, decimal balAmt) => new()
    {
        Key = key,
        Kind = kind,
        CurrencyCode = currencyCode,
        CName = name,
        BalAmt = balAmt,
    };
}

/// <summary>A document row of the customer balance detail grid (sd.report-customer-balance-detail.list, SD-BR-805), or a total row.</summary>
public sealed class CustomerBalanceDetailRow
{
    /// <summary>The grid key: the invoice id, or the total's.</summary>
    public string Key { get; set; } = "";

    public CustomerBalanceRowKind Kind { get; set; }
    public string CurrencyCode { get; set; } = "";
    public string CName { get; set; } = "";
    public string? TypeName { get; set; }
    public DateOnly? DnDt { get; set; }
    public string? DnNo { get; set; }
    public decimal TotAmt { get; set; }
    public decimal BalAmt { get; set; }
    public decimal RcptAmt { get; set; }
    public decimal DcAmt { get; set; }
    public decimal CreditAmt { get; set; }

    /// <summary>The customer's running balance; empty on a total row.</summary>
    public decimal? CumAmt { get; set; }

    /// <summary>The documents, then a row per currency total and the base total. typeName gives the shown type of an invoice type.</summary>
    public static IReadOnlyList<CustomerBalanceDetailRow> From(
        CustomerBalanceReportDto<CustomerBalanceDetailRowDto> report, Func<string, string> typeName, Func<string, string> totalOf,
        Func<string, string> baseTotal) =>
    [
        .. report.Rows.Select(r => Document(r, typeName)),
        .. report.Rows.Count == 0 ? [] : Totals(report, totalOf, baseTotal),
    ];

    private static CustomerBalanceDetailRow Document(CustomerBalanceDetailRowDto r, Func<string, string> typeName)
    {
        var row = Of(CustomerBalanceRowKind.Row, r.SalesInvoiceId.ToString(CultureInfo.InvariantCulture), r.CurrencyCode, r.CName, r.Amounts);
        row.TypeName = typeName(r.Type);
        row.DnDt = r.DnDt;
        row.DnNo = r.DnNo;
        row.CumAmt = r.CumAmt;
        return row;
    }

    private static IEnumerable<CustomerBalanceDetailRow> Totals(
        CustomerBalanceReportDto<CustomerBalanceDetailRowDto> report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.CurrencyTotals.Select(t => Of(CustomerBalanceRowKind.CurrencyTotal, "total-" + t.CurrencyCode, t.CurrencyCode,
            totalOf(t.CurrencyCode), t.Amounts)),
        Of(CustomerBalanceRowKind.BaseTotal, "total-base", report.BaseCurrencyCode, baseTotal(report.BaseCurrencyCode), report.BaseTotal),
    ];

    private static CustomerBalanceDetailRow Of(
        CustomerBalanceRowKind kind, string key, string currencyCode, string name, CustomerBalanceAmountsDto a) => new()
        {
            Key = key,
            Kind = kind,
            CurrencyCode = currencyCode,
            CName = name,
            TotAmt = a.TotAmt,
            BalAmt = a.BalAmt,
            RcptAmt = a.RcptAmt,
            DcAmt = a.DcAmt,
            CreditAmt = a.CreditAmt,
        };
}

/// <summary>
/// The customer balance grids: amounts with the most decimals of the currencies in use, since one grid shows every currency
/// (BC-BR-421).
/// </summary>
public static class CustomerBalanceGrid
{
    public static IReadOnlyList<string> AmountColumns { get; } = ["totAmt", "balAmt", "rcptAmt", "dcAmt", "creditAmt", "cumAmt"];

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
