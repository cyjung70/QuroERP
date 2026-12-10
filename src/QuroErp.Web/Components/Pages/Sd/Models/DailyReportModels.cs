using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>A row of the daily report grid (sd.report-daily.list, SD-BR-810): a document of the day with its partner and amount.</summary>
public sealed class DailyReportRow
{
    /// <summary>The grid key: the type and the document id.</summary>
    public string Key { get; set; } = "";

    public string TransType { get; set; } = "";
    public string TypeName { get; set; } = "";
    public string TransNo { get; set; } = "";
    public string PartnerName { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal Amount { get; set; }

    /// <summary>The report's rows as the API orders them; typeName gives the shown name of a type.</summary>
    public static IReadOnlyList<DailyReportRow> From(DailyReportDto report, Func<string, string> typeName) =>
    [
        .. report.Rows.Select(r => new DailyReportRow
        {
            Key = r.TransType + "-" + r.DocumentId.ToString(CultureInfo.InvariantCulture),
            TransType = r.TransType,
            TypeName = typeName(r.TransType),
            TransNo = r.TransNo,
            PartnerName = r.PartnerName,
            CurrencyCode = r.CurrencyCode,
            Amount = r.Amount,
        }),
    ];

    /// <summary>The resource key of a type's name (IV, CM, GR, PY, CR).</summary>
    public static string TypeKey(string transType) => "Sd.DailyReport.Type." + transType;
}

/// <summary>The daily report grid: amounts with the most decimals of the currencies in use, since one grid shows every currency (BC-BR-421).</summary>
public static class DailyReportGrid
{
    public static GridDef Adjust(GridDef grid, int amountDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => c.Id == "amount" ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) } : c),
        ],
    };
}
