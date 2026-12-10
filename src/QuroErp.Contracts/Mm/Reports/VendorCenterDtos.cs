namespace QuroErp.Contracts.Mm.Reports;

/// <summary>Vendor center report routes (MM-UC-026).</summary>
public static class VendorCenterRoutes
{
    public const string Base = "api/mm/reports/vendor-center";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// Vendor center conditions (MM-BR-977). VendorName matches the start of the vendor name, any case; without it every vendor.
/// ValidFlag Y or N filters by the vendor's use flag (DISPLAY_OPTIONS); anything else gives every vendor.
/// </summary>
public sealed class VendorCenterQuery
{
    public string? VendorName { get; init; }

    public string? ValidFlag { get; init; }
}

/// <summary>
/// A vendor's current amount due in one document currency: the sum of its supplier invoices' balances, Debit Memos included and
/// void ones left out (MM-BR-977, MM-BR-971). A vendor with nothing due shows once with 0 in its own currency.
/// </summary>
public sealed record VendorCenterRowDto(long VendorId, string VName, string CurrencyCode, decimal AmtDue);
