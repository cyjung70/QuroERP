namespace QuroErp.Contracts.Mm.Reports;

/// <summary>Item transaction report routes (MM-UC-025).</summary>
public static class ItemTransactionRoutes
{
    public const string Base = "api/mm/reports/item-transactions";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// Item transaction conditions (MM-BR-819): the item (required) and the period, both days included. Without To it is today in the
/// company time zone; without From it is 120 days before To.
/// </summary>
public sealed class ItemTransactionQuery
{
    public long? ItemId { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }
}

/// <summary>
/// A row of the item transaction report: one document of the item (MM-BR-819). DocType is PO, GR, UR, TR, SO, SH, IV, CM or CT.
/// Qty is the sum of the item's lines in stock direction; Amount the document amount of those lines, positive, in CurrencyCode
/// (null: the base currency). A stock transfer has a row for the sending warehouse (−) and one for the receiving warehouse (+).
/// </summary>
public sealed record ItemTransactionRowDto(
    DateOnly DocDt, string? DocNo, string DocType, long DocId, string? PartnerName, string? WarehouseCode, decimal Qty, decimal Amount,
    string? CurrencyCode);
