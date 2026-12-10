using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>A row of the customer transaction grid (sd.report-customer-transactions.list, SD-BR-808).</summary>
public sealed class CustomerTransactionRow
{
    /// <summary>The grid key: the type and the document id.</summary>
    public string Key { get; set; } = "";

    public DateOnly TransDt { get; set; }
    public string TransNo { get; set; } = "";
    public string TransType { get; set; } = "";
    public string TypeName { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal? SoAmt { get; set; }
    public decimal? InvoiceAmt { get; set; }
    public decimal? PaymentAmt { get; set; }
    public decimal? BalAmt { get; set; }
    public decimal? ApplyCreditAmt { get; set; }
    public decimal? DcAmt { get; set; }

    /// <summary>The rows of the report in its order; typeName gives the shown name of a type.</summary>
    public static IReadOnlyList<CustomerTransactionRow> From(CustomerTransactionReportDto report, Func<string, string> typeName) =>
    [
        .. report.Rows.Select(r => new CustomerTransactionRow
        {
            Key = r.TransType + "-" + r.DocumentId.ToString(CultureInfo.InvariantCulture),
            TransDt = r.TransDt,
            TransNo = r.TransNo,
            TransType = r.TransType,
            TypeName = typeName(r.TransType),
            CurrencyCode = r.CurrencyCode,
            SoAmt = r.SoAmt,
            InvoiceAmt = r.InvoiceAmt,
            PaymentAmt = r.PaymentAmt,
            BalAmt = r.BalAmt,
            ApplyCreditAmt = r.ApplyCreditAmt,
            DcAmt = r.DcAmt,
        }),
    ];
}

/// <summary>The customer transaction grid and the document screens its rows open (SD-BR-808).</summary>
public static class CustomerTransactionGrid
{
    private static readonly HashSet<string> AmountColumns =
        new(["soAmt", "invoiceAmt", "paymentAmt", "balAmt", "applyCreditAmt", "dcAmt"], StringComparer.Ordinal);

    /// <summary>The screen of a row's document with its number. Null for an unknown type.</summary>
    public static string? DocumentPath(string transType, string transNo)
    {
        var screen = transType switch
        {
            "SO" => "/sd/sales-order/",
            "IV" => "/sd/sales-invoice/",
            "CM" => "/sd/credit-memo/",
            "CR" => "/sd/ar-receipt/",
            _ => null,
        };
        return screen is null || string.IsNullOrEmpty(transNo) ? null : screen + Uri.EscapeDataString(transNo);
    }

    /// <summary>Amounts with the most decimals of the currencies in use, since one grid shows every currency (BC-BR-421).</summary>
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
