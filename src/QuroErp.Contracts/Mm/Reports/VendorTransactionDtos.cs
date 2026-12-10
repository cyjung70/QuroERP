namespace QuroErp.Contracts.Mm.Reports;

/// <summary>Vendor transaction report routes (MM-UC-027).</summary>
public static class VendorTransactionRoutes
{
    public const string Base = "api/mm/reports/vendor-transactions";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// Vendor transaction conditions (MM-BR-976). VendorId is required (400 Common-E-005 without it, 404 Common-E-006 when the company
/// has no such vendor). From and To are the document date period, both days included: without dates the last 120 days up to today
/// in the company time zone; a missing From is 120 days before To, a missing To is today.
/// </summary>
public sealed class VendorTransactionQuery
{
    public long? VendorId { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }
}

/// <summary>
/// A document of the vendor (MM-BR-976). TransType is PO (purchase order), GR (goods receipt), SI (supplier invoice), VR (vendor
/// return: a Debit Memo, negative) or PY (payment). DocumentId is the id of the document's own table, TransNo its number, Amount
/// its total in the document currency.
/// </summary>
public sealed record VendorTransactionRowDto(
    string TransType, long DocumentId, string TransNo, DateOnly TransDt, decimal Amount, string CurrencyCode);

/// <summary>The report: the vendor, the period it used and the documents by date, latest first (MM-BR-976).</summary>
public sealed record VendorTransactionReportDto(
    long VendorId, string VName, DateOnly From, DateOnly To, IReadOnlyList<VendorTransactionRowDto> Rows);
