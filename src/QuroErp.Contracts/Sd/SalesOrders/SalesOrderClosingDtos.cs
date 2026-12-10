namespace QuroErp.Contracts.Sd.SalesOrders;

/// <summary>Sales order closing API routes (SD-UC-005).</summary>
public static class SalesOrderClosingRoutes
{
    /// <summary>GET: the closings of the company, latest close date first.</summary>
    public const string Base = "api/sd/sales-order-closing";

    /// <summary>POST <see cref="CloseSalesOrdersRequest"/>: closes the orders of a period (SD-BR-013).</summary>
    public const string Close = "close";

    /// <summary>POST <see cref="CancelSalesOrderClosingRequest"/>: cancels the last closing (SD-BR-014).</summary>
    public const string Cancel = "cancel";
}

/// <summary>A closing: the period start (null when it has none), the closing date and who closed it when.</summary>
public sealed record SalesOrderClosingDto(long Id, DateOnly? FromDt, DateOnly CloseDt, DateTimeOffset CreatedAt, string CreatedBy);

/// <summary>
/// The period to close. FromDt is the day after the last closing date; the first closing may leave it empty. CloseDt is required.
/// </summary>
public sealed record CloseSalesOrdersRequest(DateOnly? FromDt, DateOnly? CloseDt);

/// <summary>The new closing and the number of orders it set to CL.</summary>
public sealed record CloseSalesOrdersResult(long ClosingId, int ClosedCount);

/// <summary>The closing to cancel: the last one.</summary>
public sealed record CancelSalesOrderClosingRequest(long? ClosingId);

/// <summary>The number of orders the cancel set back to SO or RE.</summary>
public sealed record CancelSalesOrderClosingResult(int ReopenedCount);
