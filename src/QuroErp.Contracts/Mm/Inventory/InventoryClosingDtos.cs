using System.ComponentModel.DataAnnotations;

namespace QuroErp.Contracts.Mm.Inventory;

/// <summary>Inventory month closing API routes (MM-UC-008, MM-UC-030). Months are YYYY-MM.</summary>
public static class InventoryClosingRoutes
{
    /// <summary>GET: the last closed month, the next target month, the DRAFT cost adjustment and the edit setting (MM-BR-406).</summary>
    public const string Base = "api/mm/inventory-closing";

    /// <summary>POST { yearMonth }: calculates the target month into a new DRAFT cost adjustment (MM-BR-416).</summary>
    public const string Calculate = Base + "/calculate";

    /// <summary>POST { yearMonth, costAdjustmentId }: confirms the DRAFT and closes the month (MM-BR-418).</summary>
    public const string Close = Base + "/close";

    /// <summary>POST { yearMonth }: reopens the last closed month (MM-BR-403), with Full Access on the closing cancel screen (MM-BR-415).</summary>
    public const string Cancel = Base + "/cancel";

    /// <summary>GET ?yearMonth=&amp;status= : cost adjustments, newest first.</summary>
    public const string CostAdjustments = "api/mm/cost-adjustments";

    /// <summary>GET one cost adjustment with its lines.</summary>
    public const string CostAdjustmentById = CostAdjustments + "/{id:long}";

    /// <summary>PUT { adjustAmt, editReason, updatedAt }: edits the adjustment amount of a DRAFT line (MM-BR-420).</summary>
    public const string CostAdjustmentLine = CostAdjustmentById + "/lines/{lineId:long}";
}

/// <param name="LastClosedMonth">YYYY-MM, null when no month is closed.</param>
/// <param name="NextTargetMonth">YYYY-MM, null when no month is closed and there is no stock movement.</param>
/// <param name="Draft">The DRAFT cost adjustment, null when there is none.</param>
/// <param name="AllowCostAdjustmentEdit">Whether DRAFT adjustment amounts can be edited (MM-BR-420).</param>
public sealed record InventoryClosingDto(
    string? LastClosedMonth, string? NextTargetMonth, CostAdjustmentDraftDto? Draft, bool AllowCostAdjustmentEdit);

public sealed record CostAdjustmentDraftDto(long CostAdjustmentId, string AdjustNo, string YearMonth, DateTimeOffset CalculatedAt);

/// <param name="YearMonth">The target month the screen shows, YYYY-MM.</param>
public sealed record CalculateClosingRequest([Required] string YearMonth);

public sealed record CalculateClosingResult(long CostAdjustmentId, string AdjustNo);

/// <param name="YearMonth">The target month the user confirmed, YYYY-MM (MM-BR-404).</param>
public sealed record CloseInventoryRequest([Required] string YearMonth, long CostAdjustmentId);

public sealed record CloseInventoryResult(string ClosedMonth, string AdjustNo);

/// <param name="YearMonth">The last closed month the user confirmed, YYYY-MM (MM-BR-404).</param>
public sealed record CancelClosingRequest([Required] string YearMonth);

public sealed record CancelClosingResult(string ReopenedMonth);

/// <summary>Cost adjustment list conditions; both are optional.</summary>
public sealed class CostAdjustmentSearchQuery
{
    /// <summary>YYYY-MM.</summary>
    public string? YearMonth { get; init; }

    /// <summary>DRAFT, CONFIRMED or CANCELLED.</summary>
    public string? Status { get; init; }
}

public sealed record CostAdjustmentSummaryDto(
    long CostAdjustmentId, string AdjustNo, string YearMonth, string Status, DateTimeOffset CalculatedAt, DateTimeOffset? ConfirmedAt,
    DateTimeOffset? CancelledAt);

public sealed record CostAdjustmentDto(
    long CostAdjustmentId, string AdjustNo, string YearMonth, string Status, DateTimeOffset CalculatedAt, string CalculatedBy,
    DateTimeOffset? ConfirmedAt, string? ConfirmedBy, DateTimeOffset? CancelledAt, string? CancelledBy, IReadOnlyList<CostAdjustmentLineDto> Lines);

/// <param name="DiffWarehouseCode">The warehouse whose closing amount took the edited difference (MM-BR-421), set on confirm.</param>
/// <param name="UpdatedAt">Send it back on PUT to detect concurrent updates.</param>
public sealed record CostAdjustmentLineDto(
    long LineId, long ItemId, string ItemCode, string? ItemName, decimal IssueQty, decimal MovingAvgAmt, decimal PeriodAvgPrc,
    decimal PeriodAvgAmt, decimal CalcAdjustAmt, decimal AdjustAmt, string? EditReason, decimal EndingQty, string? DiffWarehouseCode,
    DateTimeOffset UpdatedAt);

/// <param name="EditReason">Required when AdjustAmt differs from the computed adjustment, at most 200 characters (MM-BR-420).</param>
/// <param name="UpdatedAt">The line's UpdatedAt from the last GET (409 Common-E-004 when it changed).</param>
public sealed record UpdateCostAdjustmentLineRequest(decimal AdjustAmt, string? EditReason, DateTimeOffset UpdatedAt);
