using QuroErp.Contracts.Sd.Quotations;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// Quotation header on the quotation screen (SD-UC-053). <see cref="QuotationDto"/> is immutable, so the frame binds to this. The
/// customer is picked by name; the page keeps its id.
/// </summary>
public sealed class QuotationHeader
{
    public long Id { get; set; }

    /// <summary>VAT included document (BC-BR-549): totals are previewed with it.</summary>
    public bool TaxIncluded { get; set; }

    /// <summary>
    /// The user changed <see cref="TaxIncluded"/> on screen. A new document sends the flag only then; otherwise the API takes the
    /// earlier document's, the partner's or the company's (BC-BR-550). A saved document always sends it (BC-BR-551).
    /// </summary>
    public bool TaxIncludedChosen { get; set; }

    public string? QuotationNo { get; set; }
    public string? Status { get; set; }
    public long? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public DateOnly? QuotationDt { get; set; }
    public DateOnly? ValidTo { get; set; }
    public string? CurrencyCode { get; set; }
    public decimal? ExchangeRate { get; set; }
    public string? LostReason { get; set; }
    public string? ShipName { get; set; }
    public string? ShipAddr1 { get; set; }
    public string? ShipAddr2 { get; set; }
    public string? ShipCity { get; set; }
    public string? ShipState { get; set; }
    public string? ShipZipCode { get; set; }
    public string? ShipCountry { get; set; }
    public string? ShipPhone { get; set; }
    public string? Remarks { get; set; }
    public string? DcStatus { get; set; }

    /// <summary>The default tax code that a new line takes; not saved (BC-BR-542, SD-BR-033).</summary>
    public string? TaxCode { get; set; }

    public decimal TotAmt { get; set; }

    /// <summary>A line was converted to a sales order, so the customer and currency stay (SD-BR-656).</summary>
    public bool HasConvertedLines { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    public bool IsSaved => Id != 0;

    public QuroAudit ToAudit() => new(CreatedBy, CreatedAt, UpdatedBy, UpdatedAt, null, null);

    /// <summary>A row of the find dialog: number, date, customer, status and total.</summary>
    public static QuotationHeader From(QuotationSummaryDto quotation) => new()
    {
        Id = quotation.Id,
        QuotationNo = quotation.QuotationNo,
        Status = quotation.Status,
        CustomerId = quotation.CustomerId,
        CustomerName = quotation.CustomerName,
        QuotationDt = quotation.QuotationDt,
        ValidTo = quotation.ValidTo,
        CurrencyCode = quotation.CurrencyCode,
        TotAmt = quotation.TotAmt,
    };

    /// <param name="quotation">The stored quotation.</param>
    /// <param name="defaultTaxCode">The customer's tax code, which is not stored on the quotation.</param>
    public static QuotationHeader From(QuotationDto quotation, string? defaultTaxCode) => new()
    {
        TaxCode = defaultTaxCode,
        Id = quotation.Id,
        TaxIncluded = quotation.TaxIncluded,
        QuotationNo = quotation.QuotationNo,
        Status = quotation.Status,
        CustomerId = quotation.CustomerId,
        CustomerName = quotation.CustomerName,
        QuotationDt = quotation.QuotationDt,
        ValidTo = quotation.ValidTo,
        CurrencyCode = quotation.CurrencyCode,
        ExchangeRate = quotation.ExchangeRate,
        LostReason = quotation.LostReason,
        ShipName = quotation.ShipName,
        ShipAddr1 = quotation.ShipAddr1,
        ShipAddr2 = quotation.ShipAddr2,
        ShipCity = quotation.ShipCity,
        ShipState = quotation.ShipState,
        ShipZipCode = quotation.ShipZipCode,
        ShipCountry = quotation.ShipCountry,
        ShipPhone = quotation.ShipPhone,
        Remarks = quotation.Remarks,
        DcStatus = quotation.DcStatus,
        TotAmt = quotation.TotAmt,
        HasConvertedLines = quotation.HasConvertedLines,
        UpdatedAt = quotation.UpdatedAt,
        CreatedAt = quotation.CreatedAt,
        CreatedBy = quotation.CreatedBy,
        UpdatedBy = quotation.UpdatedBy,
    };

    /// <summary>The save request with the kept lines in screen order (lines left out are deleted).</summary>
    public SaveQuotationRequest ToRequest(bool isNew, IEnumerable<QuotationLine> lines) =>
        new(
            CustomerId ?? 0,
            QuotationDt ?? DateOnly.FromDateTime(DateTime.Today),
            ValidTo,
            CurrencyCode,
            ExchangeRate,
            Clean(ShipName),
            Clean(ShipAddr1),
            Clean(ShipAddr2),
            Clean(ShipCity),
            Clean(ShipState),
            Clean(ShipZipCode),
            Clean(ShipCountry),
            Clean(ShipPhone),
            Clean(Remarks),
            [.. lines.Select(l => l.ToRequest())],
            isNew ? null : UpdatedAt,
            TaxIncluded: isNew && !TaxIncludedChosen ? null : TaxIncluded);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>A line of the quotation grid (sd.quotation.entry). Codes are shown; the ids are hidden columns.</summary>
public sealed class QuotationLine
{
    public long Id { get; set; }
    public int? Seq { get; set; }
    public long? ItemId { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public string? Unit { get; set; }
    public decimal? Qty { get; set; }
    public decimal? Prc { get; set; }
    public decimal? Amt { get; set; }
    public string? DcCd { get; set; }
    public decimal? DcRate { get; set; }
    public decimal? StdPrc { get; set; }
    public long? TaxCodeId { get; set; }
    public string? TaxCode { get; set; }
    public decimal? TaxAmt { get; set; }

    /// <summary>The quantity sales orders took from the line (SD-BR-658).</summary>
    public decimal ConvertedQty { get; set; }

    /// <summary>A converted line cannot be removed, and keeps its item, price, discount and tax code (SD-BR-656).</summary>
    public bool IsConverted() => ConvertedQty > 0;

    public static QuotationLine From(QuotationLineDto line, IReadOnlyDictionary<long, string> taxCodes) => new()
    {
        Id = line.Id,
        Seq = line.Seq,
        ItemId = line.ItemId,
        ItemCd = line.ItemCd,
        ItemName = line.ItemName,
        Unit = line.Unit,
        Qty = line.Qty,
        Prc = line.Prc,
        Amt = line.Amt,
        DcCd = line.DcCd,
        DcRate = line.DcRate,
        StdPrc = line.StdPrc,
        TaxCodeId = line.TaxCodeId,
        TaxCode = taxCodes.GetValueOrDefault(line.TaxCodeId),
        TaxAmt = line.TaxAmt,
        ConvertedQty = line.ConvertedQty,
    };

    /// <summary>An empty discount code is sent as "" (no discount), so the API does not put the customer's back (SD-BR-405).</summary>
    public SaveQuotationLineRequest ToRequest() =>
        new(Id == 0 ? null : Id, ItemId ?? 0, ItemName, Qty, Prc, DcCd?.Trim() ?? "", TaxCodeId);
}

/// <summary>
/// Visible quotation statuses (SD-BR-654) and their chips. OP and EX change and can be marked lost; LO can be reopened (SD-BR-655,
/// SD-BR-656).
/// </summary>
public static class QuotationStatus
{
    public const string Open = "OP";
    public const string Converted = "CV";
    public const string Lost = "LO";
    public const string Expired = "EX";

    /// <summary>The visible statuses in list order.</summary>
    public static IReadOnlyList<string> All { get; } = [Open, Converted, Lost, Expired];

    public static ChipKind ChipOf(string? status) => status switch
    {
        Converted => ChipKind.Ok,
        Lost => ChipKind.Danger,
        Expired => ChipKind.Warn,
        _ => ChipKind.Neutral,
    };

    /// <summary>A new quotation, or a stored one in OP or EX.</summary>
    public static bool CanSave(QuotationHeader quotation) => quotation.Status is null or Open or Expired;

    /// <summary>A stored OP or EX quotation without converted lines.</summary>
    public static bool CanDelete(QuotationHeader quotation) => quotation.Status is Open or Expired && !quotation.HasConvertedLines;

    /// <summary>A stored OP or EX quotation (SD-BR-655).</summary>
    public static bool CanMarkLost(QuotationHeader quotation) => quotation.IsSaved && quotation.Status is Open or Expired;

    /// <summary>A stored lost quotation (SD-BR-655).</summary>
    public static bool CanReopen(QuotationHeader quotation) => quotation.IsSaved && quotation.Status == Lost;
}

/// <summary>Header defaults of a new quotation.</summary>
public static class QuotationDefaults
{
    /// <summary>Days from the quotation date to the default valid-to date (SD-BR-653).</summary>
    public const int ValidDays = 30;

    /// <summary>SD-BR-653: the quotation date + 30 days.</summary>
    public static DateOnly ValidTo(DateOnly quotationDt) => quotationDt.AddDays(ValidDays);
}

/// <summary>Number formats of the quotation line columns by the document decimals (sd.quotation.entry).</summary>
public static class QuotationColumns
{
    public static IReadOnlyDictionary<string, string> Formats(SalesOrderDecimals decimals)
    {
        ArgumentNullException.ThrowIfNull(decimals);
        return new Dictionary<string, string>
        {
            ["qty"] = N(decimals.Qty),
            ["convertedQty"] = N(decimals.Qty),
            ["prc"] = N(decimals.Price),
            ["amt"] = N(decimals.Amount),
            ["taxAmt"] = N(decimals.Amount),
        };
    }

    private static string N(int decimals) => "N" + decimals.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
