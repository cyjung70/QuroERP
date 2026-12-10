using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>A row of the customer payment grid (sd.report-customer-payment.list, SD-BR-806): a receipt or a currency total.</summary>
public sealed class CustomerPaymentRow
{
    /// <summary>The grid key: the receipt id, or the total's.</summary>
    public string Key { get; set; } = "";

    public string CName { get; set; } = "";
    public string? ClsArNo { get; set; }
    public DateOnly? ClsDt { get; set; }
    public string? PayMethod { get; set; }
    public string? RefNo { get; set; }
    public string? Remarks { get; set; }
    public string CurrencyCode { get; set; } = "";
    public decimal TotalAmt { get; set; }

    /// <summary>The receipts, then a row per currency total. totalOf gives a total's title for its currency.</summary>
    public static IReadOnlyList<CustomerPaymentRow> From(CustomerPaymentReportDto report, Func<string, string> totalOf) =>
    [
        .. report.Rows.Select(r => new CustomerPaymentRow
        {
            Key = r.ArReceiptId.ToString(CultureInfo.InvariantCulture),
            CName = r.CName,
            ClsArNo = r.ClsArNo,
            ClsDt = r.ClsDt,
            PayMethod = r.PayMethod,
            RefNo = r.RefNo,
            Remarks = r.Remarks,
            CurrencyCode = r.CurrencyCode,
            TotalAmt = r.TotalAmt,
        }),
        .. report.CurrencyTotals.Select(t => new CustomerPaymentRow
        {
            Key = "total-" + t.CurrencyCode,
            CName = totalOf(t.CurrencyCode),
            CurrencyCode = t.CurrencyCode,
            TotalAmt = t.TotalAmt,
        }),
    ];
}

/// <summary>
/// The customer payment grid: amounts with the most decimals of the currencies in use, since one grid shows every currency
/// (BC-BR-421).
/// </summary>
public static class CustomerPaymentGrid
{
    public static GridDef Adjust(GridDef grid, int amountDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c =>
                c.Id == "totalAmt" ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) } : c),
        ],
    };
}
