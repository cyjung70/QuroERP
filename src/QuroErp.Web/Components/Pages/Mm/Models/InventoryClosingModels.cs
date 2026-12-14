using QuroErp.Contracts.Mm.Inventory;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// The inventory month closing header (MM-UC-008): the last closed month and the next target month (MM-BR-401, MM-BR-406), and the
/// cost adjustment on the screen — the DRAFT of the target month, or a document picked in the find dialog (MM-BR-416, MM-BR-417).
/// Every field is read-only; only the lines' adjustment amount and reason are edited (MM-BR-420).
/// </summary>
public sealed class InventoryClosingHeader
{
    public const string Draft = "DRAFT";
    public const string Confirmed = "CONFIRMED";
    public const string Cancelled = "CANCELLED";

    /// <summary>YYYY-MM, or the "none" text when no month is closed (MM-BR-406).</summary>
    public string? LastClosedMonth { get; set; }

    /// <summary>YYYY-MM; null when there is no month to close (no stock movement, MM-BR-401).</summary>
    public string? TargetMonth { get; set; }

    /// <summary>0 when the screen shows no cost adjustment.</summary>
    public long CostAdjustmentId { get; set; }

    public string? AdjustNo { get; set; }

    /// <summary>The cost adjustment's month, YYYY-MM.</summary>
    public string? YearMonth { get; set; }

    /// <summary>DRAFT, CONFIRMED or CANCELLED; null without a cost adjustment.</summary>
    public string? Status { get; set; }

    /// <summary>The translated status, shown in the header.</summary>
    public string? StatusText { get; set; }

    /// <summary>The calculation time in the company time zone, shown in the header.</summary>
    public string? CalculatedAtText { get; set; }

    public DateTimeOffset? CalculatedAt { get; set; }

    public string? CalculatedBy { get; set; }

    public DateTimeOffset? ConfirmedAt { get; set; }

    public string? ConfirmedBy { get; set; }

    /// <summary>The inventory setting allows editing the adjustment amounts (MM-BR-420).</summary>
    public bool AllowCostAdjustmentEdit { get; set; }

    /// <summary>The screen shows a cost adjustment.</summary>
    public bool HasDocument => CostAdjustmentId != 0;

    /// <summary>A DRAFT of the target month: its lines can be saved and it can be confirmed (MM-BR-418, MM-BR-419).</summary>
    public bool IsOpenDraft => HasDocument && Status == Draft && YearMonth == TargetMonth;

    /// <summary>The audit line: calculated and, once confirmed, confirmed.</summary>
    public QuroAudit? ToAudit() => HasDocument ? new QuroAudit(CalculatedBy, CalculatedAt, ConfirmedBy, ConfirmedAt) : null;

    /// <summary>The closing state without a document (no DRAFT, or before one is opened).</summary>
    public static InventoryClosingHeader From(InventoryClosingDto closing, string noneText) => new()
    {
        LastClosedMonth = closing.LastClosedMonth ?? noneText,
        TargetMonth = closing.NextTargetMonth,
        AllowCostAdjustmentEdit = closing.AllowCostAdjustmentEdit,
    };

    /// <summary>A row of the find dialog.</summary>
    public static InventoryClosingHeader From(CostAdjustmentSummaryDto summary) => new()
    {
        CostAdjustmentId = summary.CostAdjustmentId,
        AdjustNo = summary.AdjustNo,
        YearMonth = summary.YearMonth,
        Status = summary.Status,
        CalculatedAt = summary.CalculatedAt,
        ConfirmedAt = summary.ConfirmedAt,
    };

    /// <summary>The closing state with the cost adjustment's header.</summary>
    public InventoryClosingHeader With(CostAdjustmentDto document, string statusText, string calculatedAtText) => new()
    {
        LastClosedMonth = LastClosedMonth,
        TargetMonth = TargetMonth,
        AllowCostAdjustmentEdit = AllowCostAdjustmentEdit,
        CostAdjustmentId = document.CostAdjustmentId,
        AdjustNo = document.AdjustNo,
        YearMonth = document.YearMonth,
        Status = document.Status,
        StatusText = statusText,
        CalculatedAt = document.CalculatedAt,
        CalculatedAtText = calculatedAtText,
        CalculatedBy = document.CalculatedBy,
        ConfirmedAt = document.ConfirmedAt,
        ConfirmedBy = document.ConfirmedBy,
    };

    /// <summary>The status chip kind (entry-frame.md 6): a DRAFT is neutral, confirmed is done, cancelled is void.</summary>
    public static ChipKind KindOf(string? status) => status switch
    {
        Confirmed => ChipKind.Ok,
        Cancelled => ChipKind.Danger,
        _ => ChipKind.Neutral,
    };
}

/// <summary>
/// A cost adjustment line (mm.inventory-closing.entry): one item's month issue qty at the moving average and at the month total
/// average, the computed adjustment and the adjustment amount the user may edit with a reason (MM-BR-417, MM-BR-420, MM-BR-421).
/// </summary>
public sealed class CostAdjustmentLine
{
    public long LineId { get; set; }
    public long ItemId { get; set; }
    public string? ItemCode { get; set; }
    public string? ItemName { get; set; }
    public decimal IssueQty { get; set; }
    public decimal MovingAvgAmt { get; set; }
    public decimal PeriodAvgPrc { get; set; }
    public decimal PeriodAvgAmt { get; set; }
    public decimal CalcAdjustAmt { get; set; }
    public decimal? AdjustAmt { get; set; }
    public string? EditReason { get; set; }
    public decimal EndingQty { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// The adjustment amount and reason can be edited: the setting allows it (MM-BR-420) and the item ends the month above zero
    /// (MM-BR-421).
    /// </summary>
    public bool CanEdit(bool allowEdit) => allowEdit && EndingQty > 0;

    /// <summary>The amount differs from the computed one, so the reason is required (MM-BR-420).</summary>
    public bool NeedsReason => (AdjustAmt ?? 0m) != CalcAdjustAmt && string.IsNullOrWhiteSpace(EditReason);

    public static CostAdjustmentLine From(CostAdjustmentLineDto line) => new()
    {
        LineId = line.LineId,
        ItemId = line.ItemId,
        ItemCode = line.ItemCode,
        ItemName = line.ItemName,
        IssueQty = line.IssueQty,
        MovingAvgAmt = line.MovingAvgAmt,
        PeriodAvgPrc = line.PeriodAvgPrc,
        PeriodAvgAmt = line.PeriodAvgAmt,
        CalcAdjustAmt = line.CalcAdjustAmt,
        AdjustAmt = line.AdjustAmt,
        EditReason = line.EditReason,
        EndingQty = line.EndingQty,
        UpdatedAt = line.UpdatedAt,
    };

    /// <summary>The PUT body; an empty amount is 0 and an empty reason is none.</summary>
    public UpdateCostAdjustmentLineRequest ToRequest() =>
        new(AdjustAmt ?? 0m, string.IsNullOrWhiteSpace(EditReason) ? null : EditReason.Trim(), UpdatedAt);
}

/// <summary>Number formats of the cost adjustment line columns: MM qty decimals, base currency amounts and MM unit prices (BC-BR-421~423).</summary>
public static class CostAdjustmentFormats
{
    public static IReadOnlyDictionary<string, string> Of(int qtyDecimals, int amountDecimals, int priceDecimals) => new Dictionary<string, string>
    {
        ["issueQty"] = N(qtyDecimals),
        ["endingQty"] = N(qtyDecimals),
        ["movingAvgAmt"] = N(amountDecimals),
        ["periodAvgAmt"] = N(amountDecimals),
        ["calcAdjustAmt"] = N(amountDecimals),
        ["adjustAmt"] = N(amountDecimals),
        ["periodAvgPrc"] = N(priceDecimals),
    };

    private static string N(int decimals) => "N" + decimals.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
