using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>What a row of the vendor balance grids is: a vendor or supplier invoice, a currency's total, or the base total.</summary>
public enum VendorBalanceRowKind
{
    Row,
    CurrencyTotal,
    BaseTotal,
}

/// <summary>A row of the vendor balance grid (mm.report-vendor-balance.list, MM-BR-978, MM-BR-981).</summary>
public sealed class VendorBalanceRow
{
    /// <summary>The grid key: currency and vendor id, or the total's.</summary>
    public string Key { get; set; } = "";

    public VendorBalanceRowKind Kind { get; set; }
    public long VendorId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public string VName { get; set; } = "";
    public decimal BalAmt { get; set; }

    /// <summary>The vendors, then a row per currency total and the base total; totalOf and baseTotal give the totals' titles.</summary>
    public static IReadOnlyList<VendorBalanceRow> From(
        VendorBalanceReportDto<VendorBalanceRowDto> report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.Rows.Select(r => new VendorBalanceRow
        {
            Key = $"{r.CurrencyCode}-{r.VendorId.ToString(CultureInfo.InvariantCulture)}",
            Kind = VendorBalanceRowKind.Row,
            VendorId = r.VendorId,
            CurrencyCode = r.CurrencyCode,
            VName = r.VName,
            BalAmt = r.BalAmt,
        }),
        .. report.Rows.Count == 0 ? [] : Totals(report, totalOf, baseTotal),
    ];

    private static IEnumerable<VendorBalanceRow> Totals(
        VendorBalanceReportDto<VendorBalanceRowDto> report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.CurrencyTotals.Select(t => Total(VendorBalanceRowKind.CurrencyTotal, "total-" + t.CurrencyCode, t.CurrencyCode,
            totalOf(t.CurrencyCode), t.Amounts.BalAmt)),
        Total(VendorBalanceRowKind.BaseTotal, "total-base", report.BaseCurrencyCode, baseTotal(report.BaseCurrencyCode),
            report.BaseTotal.BalAmt),
    ];

    private static VendorBalanceRow Total(VendorBalanceRowKind kind, string key, string currencyCode, string name, decimal balAmt) => new()
    {
        Key = key,
        Kind = kind,
        CurrencyCode = currencyCode,
        VName = name,
        BalAmt = balAmt,
    };
}

/// <summary>A supplier invoice row of the vendor balance detail grid (mm.report-vendor-balance-detail.list, MM-BR-975), or a total row.</summary>
public sealed class VendorBalanceDetailRow
{
    /// <summary>The grid key: the supplier invoice id, or the total's.</summary>
    public string Key { get; set; } = "";

    public VendorBalanceRowKind Kind { get; set; }
    public string CurrencyCode { get; set; } = "";
    public string VName { get; set; } = "";
    public string? TypeName { get; set; }
    public DateOnly? InvoiceDt { get; set; }
    public string? InvoiceNo { get; set; }
    public string? RefNo { get; set; }
    public DateOnly? DueDt { get; set; }
    public decimal TotAmt { get; set; }
    public decimal ClsAmt { get; set; }
    public decimal BalAmt { get; set; }
    public decimal? RunAmt { get; set; }

    /// <summary>The supplier invoices, then a row per currency total and the base total. typeName gives the shown type of a type.</summary>
    public static IReadOnlyList<VendorBalanceDetailRow> From(
        VendorBalanceReportDto<VendorBalanceDetailRowDto> report, Func<string, string> typeName, Func<string, string> totalOf,
        Func<string, string> baseTotal) =>
    [
        .. report.Rows.Select(r => new VendorBalanceDetailRow
        {
            Key = r.SupplierInvoiceId.ToString(CultureInfo.InvariantCulture),
            Kind = VendorBalanceRowKind.Row,
            CurrencyCode = r.CurrencyCode,
            VName = r.VName,
            TypeName = typeName(r.Type),
            InvoiceDt = r.InvoiceDt,
            InvoiceNo = r.InvoiceNo,
            RefNo = r.RefNo,
            DueDt = r.DueDt,
            TotAmt = r.Amounts.TotAmt,
            ClsAmt = r.Amounts.ClsAmt,
            BalAmt = r.Amounts.BalAmt,
            RunAmt = r.RunAmt,
        }),
        .. report.Rows.Count == 0 ? [] : Totals(report, totalOf, baseTotal),
    ];

    private static IEnumerable<VendorBalanceDetailRow> Totals(
        VendorBalanceReportDto<VendorBalanceDetailRowDto> report, Func<string, string> totalOf, Func<string, string> baseTotal) =>
    [
        .. report.CurrencyTotals.Select(t => Total(VendorBalanceRowKind.CurrencyTotal, "total-" + t.CurrencyCode, t.CurrencyCode,
            totalOf(t.CurrencyCode), t.Amounts)),
        Total(VendorBalanceRowKind.BaseTotal, "total-base", report.BaseCurrencyCode, baseTotal(report.BaseCurrencyCode), report.BaseTotal),
    ];

    private static VendorBalanceDetailRow Total(
        VendorBalanceRowKind kind, string key, string currencyCode, string name, VendorBalanceAmountsDto a) => new()
        {
            Key = key,
            Kind = kind,
            CurrencyCode = currencyCode,
            VName = name,
            TotAmt = a.TotAmt,
            ClsAmt = a.ClsAmt,
            BalAmt = a.BalAmt,
        };
}

/// <summary>
/// The vendor balance grids: amounts with the most decimals of the currencies in use, since one grid shows every currency
/// (BC-BR-421).
/// </summary>
public static class VendorBalanceGrid
{
    public static IReadOnlyList<string> AmountColumns { get; } = ["totAmt", "clsAmt", "balAmt", "runAmt"];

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
