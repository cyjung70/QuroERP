using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A row of the purchase VAT grid (mm.report-vat-purchase.list, MM-BR-982): a business place and tax kind, or the total.</summary>
public sealed class VatPurchaseKindRow
{
    /// <summary>The grid key: business place id and tax kind, or the total's.</summary>
    public string Key { get; set; } = "";

    public bool IsTotal { get; set; }
    public string BusinessPlaceName { get; set; } = "";
    public string? BusinessRegNo { get; set; }
    public string KindName { get; set; } = "";
    public decimal SupplyAmt { get; set; }
    public decimal TaxAmt { get; set; }
    public decimal DeductibleTaxAmt { get; set; }
    public decimal NonDeductibleTaxAmt { get; set; }

    /// <summary>The tax kind rows, then the total row titled total. kindName gives the shown name of a tax kind.</summary>
    public static IReadOnlyList<VatPurchaseKindRow> From(VatPurchaseReportDto report, Func<string, string> kindName, string total) =>
    [
        .. report.Kinds.Select(k => Of(
            $"{k.BusinessPlaceId.ToString(CultureInfo.InvariantCulture)}-{k.TaxKind}", false, k.BusinessPlaceName, k.BusinessRegNo,
            kindName(k.TaxKind), k.Amounts)),
        .. report.Kinds.Count == 0 ? [] : new[] { Of("total", true, total, null, "", report.KindTotal) },
    ];

    private static VatPurchaseKindRow Of(
        string key, bool isTotal, string placeName, string? regNo, string kind, VatPurchaseAmountsDto a) => new()
        {
            Key = key,
            IsTotal = isTotal,
            BusinessPlaceName = placeName,
            BusinessRegNo = regNo,
            KindName = kind,
            SupplyAmt = a.SupplyAmt,
            TaxAmt = a.TaxAmt,
            DeductibleTaxAmt = a.DeductibleTaxAmt,
            NonDeductibleTaxAmt = a.NonDeductibleTaxAmt,
        };
}

/// <summary>A row of the vendor grid (mm.report-vat-purchase-vendor.list, MM-BR-982): a vendor's tax invoices, or the total.</summary>
public sealed class VatPurchaseVendorRow
{
    /// <summary>The grid key: business place id and vendor id, or the total's.</summary>
    public string Key { get; set; } = "";

    public bool IsTotal { get; set; }
    public string BusinessPlaceName { get; set; } = "";
    public string? BusinessRegNo { get; set; }
    public string VName { get; set; } = "";
    public decimal InvoiceCount { get; set; }
    public decimal SupplyAmt { get; set; }
    public decimal TaxAmt { get; set; }

    /// <summary>The vendor rows, then the total row titled total.</summary>
    public static IReadOnlyList<VatPurchaseVendorRow> From(VatPurchaseReportDto report, string total) =>
    [
        .. report.Vendors.Select(v => new VatPurchaseVendorRow
        {
            Key = $"{v.BusinessPlaceId.ToString(CultureInfo.InvariantCulture)}-{v.VendorId.ToString(CultureInfo.InvariantCulture)}",
            BusinessPlaceName = v.BusinessPlaceName,
            BusinessRegNo = v.BusinessRegNo,
            VName = v.VName,
            InvoiceCount = v.InvoiceCount,
            SupplyAmt = v.SupplyAmt,
            TaxAmt = v.TaxAmt,
        }),
        .. report.Vendors.Count == 0
            ? []
            : new[]
            {
                new VatPurchaseVendorRow
                {
                    Key = "total",
                    IsTotal = true,
                    BusinessPlaceName = total,
                    InvoiceCount = report.VendorTotal.InvoiceCount,
                    SupplyAmt = report.VendorTotal.SupplyAmt,
                    TaxAmt = report.VendorTotal.TaxAmt,
                },
            },
    ];
}

/// <summary>The purchase VAT grids: amounts with the base currency's decimals (BC-BR-421).</summary>
public static class VatPurchaseGrid
{
    public static IReadOnlyList<string> AmountColumns { get; } = ["supplyAmt", "taxAmt", "deductibleTaxAmt", "nonDeductibleTaxAmt"];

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
