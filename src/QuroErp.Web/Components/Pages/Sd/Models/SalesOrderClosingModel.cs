using QuroErp.Contracts.Sd.SalesOrders;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// The sales order closing form (SD-UC-005): the last closing period, the start of the next one and the closing date the user
/// enters. The API checks the period (SD-BR-013); the start date shown here is only what the screen sends.
/// </summary>
public sealed class SalesOrderClosingModel
{
    /// <summary>The last closing, which cancel removes (SD-BR-014); null before the first closing.</summary>
    public long? LastClosingId { get; set; }

    public DateOnly? LastFromDt { get; set; }

    public DateOnly? LastCloseDt { get; set; }

    /// <summary>The day after the last closing date; empty for the first closing (SD-BR-013).</summary>
    public DateOnly? StartDt { get; set; }

    public DateOnly? EndDt { get; set; }

    /// <summary>The form for the closings the API returned, latest close date first.</summary>
    public static SalesOrderClosingModel From(IReadOnlyList<SalesOrderClosingDto> closings)
    {
        var last = closings.Count == 0 ? null : closings[0];
        return new SalesOrderClosingModel
        {
            LastClosingId = last?.Id,
            LastFromDt = last?.FromDt,
            LastCloseDt = last?.CloseDt,
            StartDt = last?.CloseDt.AddDays(1),
        };
    }

    /// <summary>The close request for the period on the form.</summary>
    public CloseSalesOrdersRequest ToCloseRequest() => new(StartDt, EndDt);
}
