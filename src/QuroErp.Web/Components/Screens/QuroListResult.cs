using QuroErp.Contracts.Common;

namespace QuroErp.Web.Components.Screens;

/// <summary>
/// What a list (M, ReadOnly) reads for its search conditions: the rows and the count of each status among them, as the API gives
/// them (screen-templates.md 2 "상태 칩 필터"). The chips show the statuses in this order.
/// </summary>
public sealed record QuroListResult<TRow>(IReadOnlyList<TRow> Rows, IReadOnlyList<StatusCountDto> StatusCounts);
