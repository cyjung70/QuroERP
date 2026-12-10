using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>A row of the sales VAT grid (sd.report-vat-sales.list, SD-BR-983): a business place and tax kind, or the total.</summary>
public sealed class VatSalesKindRow
{
    /// <summary>The grid key: business place id and tax kind, or the total's.</summary>
    public string Key { get; set; } = "";

    public bool IsTotal { get; set; }
    public string BusinessPlaceName { get; set; } = "";
    public string? BusinessRegNo { get; set; }
    public string KindName { get; set; } = "";
    public decimal SupplyAmt { get; set; }
    public decimal TaxAmt { get; set; }
    public decimal BusinessSupplyAmt { get; set; }
    public decimal BusinessTaxAmt { get; set; }
    public decimal IndividualSupplyAmt { get; set; }
    public decimal IndividualTaxAmt { get; set; }

    /// <summary>The tax kind rows, then the total row titled total. kindName gives the shown name of a tax kind.</summary>
    public static IReadOnlyList<VatSalesKindRow> From(VatSalesReportDto report, Func<string, string> kindName, string total) =>
    [
        .. report.Kinds.Select(k => Of(
            $"{k.BusinessPlaceId.ToString(CultureInfo.InvariantCulture)}-{k.TaxKind}", false, k.BusinessPlaceName, k.BusinessRegNo,
            kindName(k.TaxKind), k.Amounts)),
        .. report.Kinds.Count == 0 ? [] : new[] { Of("total", true, total, null, "", report.KindTotal) },
    ];

    private static VatSalesKindRow Of(string key, bool isTotal, string placeName, string? regNo, string kind, VatSalesAmountsDto a) => new()
    {
        Key = key,
        IsTotal = isTotal,
        BusinessPlaceName = placeName,
        BusinessRegNo = regNo,
        KindName = kind,
        SupplyAmt = a.SupplyAmt,
        TaxAmt = a.TaxAmt,
        BusinessSupplyAmt = a.BusinessSupplyAmt,
        BusinessTaxAmt = a.BusinessTaxAmt,
        IndividualSupplyAmt = a.IndividualSupplyAmt,
        IndividualTaxAmt = a.IndividualTaxAmt,
    };
}

/// <summary>A row of the customer grid (sd.report-vat-sales-customer.list, SD-BR-983): a business customer's tax invoices, or the total.</summary>
public sealed class VatSalesCustomerRow
{
    /// <summary>The grid key: business place id and customer id, or the total's.</summary>
    public string Key { get; set; } = "";

    public bool IsTotal { get; set; }
    public string BusinessPlaceName { get; set; } = "";
    public string? BusinessRegNo { get; set; }
    public string CName { get; set; } = "";
    public decimal InvoiceCount { get; set; }
    public decimal SupplyAmt { get; set; }
    public decimal TaxAmt { get; set; }

    /// <summary>The customer rows, then the total row titled total.</summary>
    public static IReadOnlyList<VatSalesCustomerRow> From(VatSalesReportDto report, string total) =>
    [
        .. report.Customers.Select(c => new VatSalesCustomerRow
        {
            Key = $"{c.BusinessPlaceId.ToString(CultureInfo.InvariantCulture)}-{c.CustomerId.ToString(CultureInfo.InvariantCulture)}",
            BusinessPlaceName = c.BusinessPlaceName,
            BusinessRegNo = c.BusinessRegNo,
            CName = c.CName,
            InvoiceCount = c.InvoiceCount,
            SupplyAmt = c.SupplyAmt,
            TaxAmt = c.TaxAmt,
        }),
        .. report.Customers.Count == 0
            ? []
            : new[]
            {
                new VatSalesCustomerRow
                {
                    Key = "total",
                    IsTotal = true,
                    BusinessPlaceName = total,
                    InvoiceCount = report.CustomerTotal.InvoiceCount,
                    SupplyAmt = report.CustomerTotal.SupplyAmt,
                    TaxAmt = report.CustomerTotal.TaxAmt,
                },
            },
    ];
}

/// <summary>The sales VAT grids: amounts with the base currency's decimals (BC-BR-421).</summary>
public static class VatSalesGrid
{
    public static IReadOnlyList<string> AmountColumns { get; } =
        ["supplyAmt", "taxAmt", "businessSupplyAmt", "businessTaxAmt", "individualSupplyAmt", "individualTaxAmt"];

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
