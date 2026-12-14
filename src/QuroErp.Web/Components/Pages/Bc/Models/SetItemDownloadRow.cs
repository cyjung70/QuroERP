using System.Globalization;
using QuroErp.Contracts.Bc.SetItems;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>A row of the set item download grid (bc.set-item-download): a component of a Kit or Set (SD-BR-510).</summary>
public sealed class SetItemDownloadRow
{
    /// <summary>
    /// The grid key. It has the search number because the paged grid keeps the values of a row key it already has: another search
    /// must show what the server has now.
    /// </summary>
    public string Key { get; set; } = "";

    public string SetItemCd { get; set; } = "";
    public int Seq { get; set; }
    public string ItemCd { get; set; } = "";
    public string? ItemName { get; set; }
    public string? Unit { get; set; }
    public decimal Qty { get; set; }

    public static SetItemDownloadRow From(SetComponentListRowDto row, int searchNo) => new()
    {
        Key = string.Create(CultureInfo.InvariantCulture, $"{searchNo}/{row.Seq}/{row.SetItemCd}"),
        SetItemCd = row.SetItemCd,
        Seq = row.Seq,
        ItemCd = row.ItemCd,
        ItemName = row.ItemName,
        Unit = row.Unit,
        Qty = row.Qty,
    };
}
