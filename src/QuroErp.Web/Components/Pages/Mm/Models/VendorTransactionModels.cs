using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A row of the vendor transaction grid (mm.report-vendor-transactions.list, MM-BR-976).</summary>
public sealed class VendorTransactionRow
{
    /// <summary>The grid key: the type and the document id.</summary>
    public string Key { get; set; } = "";

    public DateOnly TransDt { get; set; }
    public string TransNo { get; set; } = "";
    public string TransType { get; set; } = "";
    public string TypeName { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal Amount { get; set; }

    /// <summary>The rows of the report in its order; typeName gives the shown name of a type.</summary>
    public static IReadOnlyList<VendorTransactionRow> From(VendorTransactionReportDto report, Func<string, string> typeName) =>
    [
        .. report.Rows.Select(r => new VendorTransactionRow
        {
            Key = r.TransType + "-" + r.DocumentId.ToString(CultureInfo.InvariantCulture),
            TransDt = r.TransDt,
            TransNo = r.TransNo,
            TransType = r.TransType,
            TypeName = typeName(r.TransType),
            CurrencyCode = r.CurrencyCode,
            Amount = r.Amount,
        }),
    ];
}

/// <summary>The vendor transaction grid and the document screens its rows open (MM-BR-976).</summary>
public static class VendorTransactionGrid
{
    /// <summary>
    /// MM-BR-976: the screen of a row's document with its number. A vendor return is a Debit Memo, which the supplier invoice
    /// screen shows. Null for an unknown type.
    /// </summary>
    public static string? DocumentPath(string transType, string transNo)
    {
        var screen = transType switch
        {
            "PO" => "/mm/purchase-order/",
            "GR" => "/mm/goods-receipt/",
            "SI" or "VR" => "/mm/supplier-invoice/",
            "PY" => "/mm/ap-payment/",
            _ => null,
        };
        return screen is null || string.IsNullOrEmpty(transNo) ? null : screen + Uri.EscapeDataString(transNo);
    }

    /// <summary>Amounts with the most decimals of the currencies in use, since one grid shows every currency (BC-BR-421).</summary>
    public static GridDef Adjust(GridDef grid, int amountDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => c.Id == "amount" ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) } : c),
        ],
    };
}
