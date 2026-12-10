using System.Globalization;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Sd.Quotations;

/// <summary>Quotation statuses (SD-BR-654). OP and LO are stored; CV and EX are computed when read.</summary>
public static class QuotationStatus
{
    /// <summary>Open.</summary>
    public const string Open = "OP";

    /// <summary>Every line converted in full to sales orders.</summary>
    public const string Converted = "CV";

    /// <summary>Lost, set by the user with a reason (SD-BR-655).</summary>
    public const string Lost = "LO";

    /// <summary>Open, but valid_to is before today.</summary>
    public const string Expired = "EX";

    /// <summary>The statuses the list can filter on.</summary>
    public static IReadOnlyList<string> All { get; } = [Open, Converted, Lost, Expired];
}

/// <summary>A quotation line's quantity and the quantity sales orders took from it (SD-BR-658).</summary>
public sealed record QuotationLineQty(decimal Qty, decimal ConvertedQty);

/// <summary>A stored quotation line as a save compares it: id, item, quantity and converted quantity.</summary>
public sealed record QuotationStoredLine(long Id, long ItemId, decimal Qty, decimal ConvertedQty);

/// <summary>A line of the save request: its stored id (null for a new line), item and quantity.</summary>
public sealed record QuotationRequestLine(long? Id, long ItemId, decimal Qty);

/// <summary>
/// Quotation rules checked on the server (docs/business-rules/SD/quotation.md). Line amounts are computed as on a sales order
/// (SD-BR-651, <see cref="SalesOrders.SalesOrderEntryRules.CalculateLines"/>).
/// </summary>
public static class QuotationRules
{
    /// <summary>valid_to is before the quotation date (SD-BR-653). Args: valid to, quotation date (yyyy-MM-dd).</summary>
    public const string ValidToCode = "SD-E-653";

    /// <summary>The status cannot change this way (SD-BR-655). Args: quotation no, visible status.</summary>
    public const string StatusCode = "SD-E-655";

    /// <summary>The quotation or its converted lines cannot change (SD-BR-656). Arg: quotation no.</summary>
    public const string NotEditableCode = "SD-E-656";

    /// <summary>Days from the quotation date to the default valid_to (SD-BR-653).</summary>
    public const int DefaultValidDays = 30;

    /// <summary>SD-BR-653: the quotation date + 30 days.</summary>
    public static DateOnly DefaultValidTo(DateOnly quotationDt) => quotationDt.AddDays(DefaultValidDays);

    /// <summary>SD-BR-653: valid_to is not before the quotation date.</summary>
    /// <exception cref="DomainException">SD-E-653.</exception>
    public static void EnsureValidTo(DateOnly quotationDt, DateOnly validTo)
    {
        if (validTo < quotationDt)
        {
            throw new DomainException(ValidToCode, Iso(validTo), Iso(quotationDt));
        }
    }

    /// <summary>
    /// SD-BR-654: CV when there are lines and every line's converted quantity reaches its quantity; else EX when the stored status is
    /// OP and valid_to is before today; else the stored status.
    /// </summary>
    public static string VisibleStatus(string storedStatus, IReadOnlyCollection<QuotationLineQty> lines, DateOnly validTo, DateOnly today)
    {
        if (lines.Count > 0 && lines.All(l => l.ConvertedQty >= l.Qty))
        {
            return QuotationStatus.Converted;
        }
        return storedStatus == QuotationStatus.Open && validTo < today ? QuotationStatus.Expired : storedStatus;
    }

    /// <summary>SD-BR-656: only an OP or EX quotation is changed or deleted.</summary>
    /// <exception cref="DomainException">SD-E-656.</exception>
    public static void EnsureEditable(string visibleStatus, string quotationNo)
    {
        if (visibleStatus is not (QuotationStatus.Open or QuotationStatus.Expired))
        {
            throw new DomainException(NotEditableCode, quotationNo);
        }
    }

    /// <summary>SD-BR-656: a quotation with converted lines is not deleted.</summary>
    /// <exception cref="DomainException">SD-E-656.</exception>
    public static void EnsureDeletable(string visibleStatus, IEnumerable<QuotationStoredLine> lines, string quotationNo)
    {
        EnsureEditable(visibleStatus, quotationNo);
        if (lines.Any(l => l.ConvertedQty > 0))
        {
            throw new DomainException(NotEditableCode, quotationNo);
        }
    }

    /// <summary>
    /// SD-BR-656: a converted line stays (not deleted, same item) and keeps at least its converted quantity, and the customer and
    /// currency stay while any line is converted.
    /// </summary>
    /// <exception cref="DomainException">SD-E-656.</exception>
    public static void EnsureLineChanges(
        IReadOnlyList<QuotationStoredLine> stored, IReadOnlyList<QuotationRequestLine> request, bool customerOrCurrencyChanged, string quotationNo)
    {
        var requested = request.Where(l => l.Id is not null).GroupBy(l => l.Id!.Value).ToDictionary(g => g.Key, g => g.First());
        foreach (var line in stored.Where(l => l.ConvertedQty > 0))
        {
            if (customerOrCurrencyChanged
                || !requested.TryGetValue(line.Id, out var kept)
                || kept.ItemId != line.ItemId
                || kept.Qty < line.ConvertedQty)
            {
                throw new DomainException(NotEditableCode, quotationNo);
            }
        }
    }

    /// <summary>SD-BR-655: an OP quotation (also when expired) becomes lost with a reason; a CV or LO one does not.</summary>
    /// <exception cref="DomainException">SD-E-655; Common-E-005 without a reason.</exception>
    public static void EnsureCanMarkLost(string visibleStatus, string? reason, string quotationNo)
    {
        if (visibleStatus is not (QuotationStatus.Open or QuotationStatus.Expired))
        {
            throw new DomainException(StatusCode, quotationNo, visibleStatus);
        }
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Common-E-005", "reason");
        }
    }

    /// <summary>SD-BR-655: only a lost quotation is reopened.</summary>
    /// <exception cref="DomainException">SD-E-655.</exception>
    public static void EnsureCanReopen(string storedStatus, string visibleStatus, string quotationNo)
    {
        if (storedStatus != QuotationStatus.Lost)
        {
            throw new DomainException(StatusCode, quotationNo, visibleStatus);
        }
    }

    private static string Iso(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
