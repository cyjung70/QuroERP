using System.Globalization;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Sd.SalesOrders;

/// <summary>A stored sales order closing (sd_sales_order_closing). FromDt is null when the period has no start.</summary>
public sealed record SalesOrderClosingPeriod(long Id, DateOnly? FromDt, DateOnly CloseDt, DateTimeOffset CreatedAt, string CreatedBy);

/// <summary>
/// Sales order closing (SD-UC-005). Closing sets every order dated in the period to CL and records the period (SD-BR-013);
/// cancelling the last closing reopens its orders by their shipped qty and removes the record (SD-BR-014). Closed orders are not
/// offered for shipment (SD-BR-015, SD-BR-172).
/// </summary>
public static class SalesOrderClosing
{
    /// <summary>
    /// The period cannot be closed: it must start the day after the last closing date and end on or after its start.
    /// Args: fromDt, closeDt, the start it must have (empty when there is no closing yet).
    /// </summary>
    public const string PeriodCode = "SD-E-013";

    /// <summary>Only the last closing can be cancelled (SD-BR-014). Args: close date of the last closing.</summary>
    public const string NotLastCode = "SD-E-014";

    /// <summary>
    /// SD-BR-013: the start of a new period. After a closing it is the day after the last closing date; the first closing may
    /// have no start (every order up to closeDt). The end is on or after the start.
    /// </summary>
    /// <param name="last">The closing with the latest close date, or null.</param>
    /// <exception cref="DomainException">SD-E-013 when the period does not follow the last closing or ends before it starts.</exception>
    public static void EnsurePeriod(DateOnly? fromDt, DateOnly closeDt, SalesOrderClosingPeriod? last)
    {
        var start = last?.CloseDt.AddDays(1);
        var follows = start is null || fromDt == start;
        if (!follows || fromDt > closeDt)
        {
            throw new DomainException(PeriodCode, Format(fromDt), Format(closeDt), Format(start));
        }
    }

    /// <summary>The closing with the latest close date, or null when there is none.</summary>
    public static SalesOrderClosingPeriod? Last(IEnumerable<SalesOrderClosingPeriod> closings) => closings.MaxBy(c => c.CloseDt);

    /// <summary>SD-BR-014: only the closing with the latest close date can be cancelled.</summary>
    /// <param name="closings">Every closing of the company.</param>
    /// <returns>The args of SD-E-014 when <paramref name="closingId"/> is not the last closing, otherwise null.</returns>
    public static object[]? NotLastArgs(long closingId, IEnumerable<SalesOrderClosingPeriod> closings) =>
        Last(closings) is { } last && last.Id != closingId ? [Format(last.CloseDt)] : null;

    /// <summary>
    /// The first order date a cancelled closing reopens: its start, or for a stored closing without one, the day after the closing
    /// before it (null: every order up to its close date).
    /// </summary>
    public static DateOnly? ReopenFrom(SalesOrderClosingPeriod closing, IEnumerable<SalesOrderClosingPeriod> closings)
    {
        ArgumentNullException.ThrowIfNull(closing);
        return closing.FromDt ?? closings.Where(c => c.CloseDt < closing.CloseDt).MaxBy(c => c.CloseDt)?.CloseDt.AddDays(1);
    }

    /// <summary>
    /// SD-BR-014: the status of an order a cancelled closing reopens: SO when nothing is shipped, RE when some is. An order with
    /// nothing left to ship stays CL, as a shipment would set it (SD-BR-012).
    /// </summary>
    public static string ReopenedStatus(IEnumerable<(decimal SoQty, decimal ShipQty)> lines) => SalesOrderStatus.FromShipments(lines);

    private static string Format(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
}
