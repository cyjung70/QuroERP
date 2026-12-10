using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A row of the vendor center grid (mm.report-vendor-center.list, MM-BR-977): a vendor's amount due in one currency.</summary>
public sealed class VendorCenterRow
{
    /// <summary>The grid key: vendor id and currency.</summary>
    public string Key { get; set; } = "";

    public long VendorId { get; set; }
    public string VName { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal AmtDue { get; set; }

    public static VendorCenterRow From(VendorCenterRowDto row) => new()
    {
        Key = $"{row.VendorId.ToString(CultureInfo.InvariantCulture)}-{row.CurrencyCode}",
        VendorId = row.VendorId,
        VName = row.VName,
        CurrencyCode = row.CurrencyCode,
        AmtDue = row.AmtDue,
    };
}

/// <summary>The vendor center grid: the amount with the most decimals of the currencies in use, since one grid shows every currency (BC-BR-421).</summary>
public static class VendorCenterGrid
{
    public static GridDef Adjust(GridDef grid, int amountDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => c.Id == "amtDue" ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) } : c),
        ],
    };
}
