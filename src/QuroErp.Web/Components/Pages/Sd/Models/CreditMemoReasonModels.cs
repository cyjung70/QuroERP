using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>A customer row of the Credit Memo reason grid (sd.report-credit-memo-reason.list, SD-BR-964).</summary>
public sealed class CreditMemoReasonRow
{
    /// <summary>The grid key: the customer id.</summary>
    public string Key { get; set; } = "";

    public long CustomerId { get; set; }
    public string CName { get; set; } = "";
    public int CmReason01 { get; set; }
    public int CmReason02 { get; set; }
    public int CmReason03 { get; set; }
    public int CmReason04 { get; set; }
    public int CmReason05 { get; set; }
    public int CmReason06 { get; set; }
    public int CmReason07 { get; set; }
    public int CmReason08 { get; set; }
    public decimal CmAmt { get; set; }

    public static CreditMemoReasonRow From(CreditMemoReasonRowDto row) => new()
    {
        Key = row.CustomerId.ToString(CultureInfo.InvariantCulture),
        CustomerId = row.CustomerId,
        CName = row.CName,
        CmReason01 = row.CmReason01,
        CmReason02 = row.CmReason02,
        CmReason03 = row.CmReason03,
        CmReason04 = row.CmReason04,
        CmReason05 = row.CmReason05,
        CmReason06 = row.CmReason06,
        CmReason07 = row.CmReason07,
        CmReason08 = row.CmReason08,
        CmAmt = row.CmAmt,
    };
}

/// <summary>The number format of the Credit Memo reason grid: the amount with the base currency's decimals (BC-BR-421).</summary>
public static class CreditMemoReasonGrid
{
    public const string AmountColumn = "cmAmt";

    public static GridDef Adjust(GridDef grid, SalesOrderDecimals decimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => c.Id == AmountColumn
                ? c with { Fmt = "N" + decimals.BaseAmount.ToString(CultureInfo.InvariantCulture) }
                : c),
        ],
    };
}
