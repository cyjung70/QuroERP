using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A row of the item transaction grid (mm.report-item-transactions.list): one document of the item (MM-BR-819).</summary>
public sealed class ItemTransactionRow
{
    /// <summary>The grid key: the type, document id and, for a transfer, the side.</summary>
    public string Key { get; set; } = "";

    public DateOnly? DocDt { get; set; }
    public string? DocNo { get; set; }
    public string DocType { get; set; } = "";
    public string? DocTypeText { get; set; }
    public long DocId { get; set; }
    public string? PartnerName { get; set; }
    public string? WarehouseCode { get; set; }
    public decimal Qty { get; set; }
    public decimal Amount { get; set; }
    public string? CurrencyCode { get; set; }

    /// <summary>The row of a DTO; <paramref name="typeText"/> gives the type's name in the user's language.</summary>
    public static ItemTransactionRow From(ItemTransactionRowDto row, Func<string, string> typeText) => new()
    {
        Key = string.Create(CultureInfo.InvariantCulture, $"{row.DocType}-{row.DocId}-{(row.Qty < 0 ? "out" : "in")}"),
        DocDt = row.DocDt,
        DocNo = row.DocNo,
        DocType = row.DocType,
        DocTypeText = typeText(row.DocType),
        DocId = row.DocId,
        PartnerName = row.PartnerName,
        WarehouseCode = row.WarehouseCode,
        Qty = row.Qty,
        Amount = row.Amount,
        CurrencyCode = row.CurrencyCode,
    };
}

/// <summary>The item transaction grid and the document screens its rows open (MM-UC-025-T09).</summary>
public static class ItemTransactionGrid
{
    // The document screens of the types that have one; unplanned receipts, stock transfers and stock counts have none yet
    private static readonly Dictionary<string, string> DocumentPages = new(StringComparer.Ordinal)
    {
        ["PO"] = "/mm/purchase-order/",
        ["GR"] = "/mm/goods-receipt/",
        ["SO"] = "/sd/sales-order/",
        ["SH"] = "/sd/shipment/",
        ["IV"] = "/sd/sales-invoice/",
        ["CM"] = "/sd/credit-memo/",
    };

    /// <summary>The screen of the row's document with its number, or null when the type has no document screen.</summary>
    public static string? DocumentLink(string docType, string? docNo) =>
        DocumentPages.TryGetValue(docType, out var page) && !string.IsNullOrWhiteSpace(docNo) ? page + Uri.EscapeDataString(docNo) : null;

    /// <summary>Quantities with the MM qty decimals, amounts with the base currency's (BC-BR-421, BC-BR-423).</summary>
    public static GridDef Adjust(GridDef grid, int qtyDecimals, int amountDecimals)
    {
        var qty = "N" + qtyDecimals.ToString(CultureInfo.InvariantCulture);
        var amount = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture);
        return grid with
        {
            Columns = [.. grid.Columns.Select(c => c.Id == "qty" ? c with { Fmt = qty } : c.Id == "amount" ? c with { Fmt = amount } : c)],
        };
    }
}
