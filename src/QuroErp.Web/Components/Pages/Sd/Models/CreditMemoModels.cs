using System.Globalization;
using QuroErp.Contracts.Sd.CreditMemos;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// Credit Memo header on the Credit Memo screen (SD-UC-004). <see cref="CreditMemoDto"/> is immutable, so the frame binds to this.
/// Amounts are positive as the API returns them (SD-BR-201). The address is the customer's, shown only; the eight reasons are
/// checks (SD-BR-208).
/// </summary>
public sealed class CreditMemoHeader
{
    public const int ReasonCount = 8;

    public long Id { get; set; }

    /// <summary>VAT included document (BC-BR-549): totals are previewed with it.</summary>
    public bool TaxIncluded { get; set; }

    /// <summary>
    /// The user changed <see cref="TaxIncluded"/> on screen. A new document sends the flag only then; otherwise the API takes the
    /// earlier document's, the partner's or the company's (BC-BR-550). A saved document always sends it (BC-BR-551).
    /// </summary>
    public bool TaxIncludedChosen { get; set; }

    public string? DnNo { get; set; }
    public string? Status { get; set; }
    public long? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public string? Addr1 { get; set; }
    public string? Addr2 { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Country { get; set; }
    public string? ZipCode { get; set; }
    public DateOnly? DnDt { get; set; }
    public string? CurrencyCode { get; set; }
    public string? Rep { get; set; }
    public string? Remarks { get; set; }
    public bool CmReason01 { get; set; }
    public bool CmReason02 { get; set; }
    public bool CmReason03 { get; set; }
    public bool CmReason04 { get; set; }
    public bool CmReason05 { get; set; }
    public bool CmReason06 { get; set; }
    public bool CmReason07 { get; set; }
    public bool CmReason08 { get; set; }
    public decimal SupplyAmt { get; set; }
    public decimal TaxAmt { get; set; }
    public decimal TotDnAmt { get; set; }
    public decimal BalAmt { get; set; }

    /// <summary>Part of it is applied to an invoice (SD-BR-203).</summary>
    public bool Applied { get; set; }

    /// <summary>A sales return or an unshipped cancellation made it (SD-BR-203, SD-BR-558); <see cref="OriginalDnNo"/> is that invoice.</summary>
    public bool MadeByDocument { get; set; }
    public string? OriginalDnNo { get; set; }

    /// <summary>A migrated Credit Memo that took stock back; read only (SD-BR-214).</summary>
    public bool Restocked { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    /// <summary>A saved Credit Memo keeps its customer (SD-BR-212).</summary>
    public bool IsSaved => Id != 0;

    /// <summary>
    /// A new Credit Memo, or a saved one that is not applied, made by a document, void or restocked (SD-BR-203, SD-BR-211,
    /// SD-BR-214).
    /// </summary>
    public bool IsEditable => !IsSaved || (!Applied && !MadeByDocument && !Restocked && Status != CreditMemoStatus.Void);

    public QuroAudit ToAudit() => new(CreatedBy, CreatedAt, UpdatedBy, UpdatedAt, null, null);

    /// <summary>The reason checks in order (SD-BR-208).</summary>
    public IReadOnlyList<bool> Reasons =>
        [CmReason01, CmReason02, CmReason03, CmReason04, CmReason05, CmReason06, CmReason07, CmReason08];

    /// <summary>The property of the reason check at index 0 to 7.</summary>
    public static string ReasonField(int index) => "CmReason" + (index + 1).ToString("00", CultureInfo.InvariantCulture);

    /// <summary>A row of the find dialog: number, date, customer, status, total and balance.</summary>
    public static CreditMemoHeader From(CreditMemoSummaryDto memo) => new()
    {
        Id = memo.Id,
        DnNo = memo.DnNo,
        Status = memo.Status,
        CustomerId = memo.CustomerId,
        CustomerName = memo.CustomerName,
        DnDt = memo.DnDt,
        CurrencyCode = memo.CurrencyCode,
        TotDnAmt = memo.TotDnAmt,
        BalAmt = memo.BalAmt,
    };

    public static CreditMemoHeader From(CreditMemoDto memo)
    {
        var reasons = memo.Reasons;
        bool Reason(int index) => index < reasons.Count && reasons[index];
        return new CreditMemoHeader
        {
            Id = memo.Id,
            TaxIncluded = memo.TaxIncluded,
            DnNo = memo.DnNo,
            Status = memo.Status,
            CustomerId = memo.CustomerId,
            CustomerName = memo.CustomerName,
            Addr1 = memo.Addr1,
            Addr2 = memo.Addr2,
            City = memo.City,
            State = memo.State,
            Country = memo.Country,
            ZipCode = memo.ZipCode,
            DnDt = memo.DnDt,
            CurrencyCode = memo.CurrencyCode,
            Rep = memo.Rep,
            Remarks = memo.Remarks,
            CmReason01 = Reason(0),
            CmReason02 = Reason(1),
            CmReason03 = Reason(2),
            CmReason04 = Reason(3),
            CmReason05 = Reason(4),
            CmReason06 = Reason(5),
            CmReason07 = Reason(6),
            CmReason08 = Reason(7),
            SupplyAmt = memo.SupplyAmt,
            TaxAmt = memo.TaxAmt,
            TotDnAmt = memo.TotDnAmt,
            BalAmt = memo.BalAmt,
            Applied = memo.Applied,
            MadeByDocument = memo.MadeByDocument,
            OriginalDnNo = memo.OriginalDnNo,
            Restocked = memo.Restocked,
            UpdatedAt = memo.UpdatedAt,
            CreatedAt = memo.CreatedAt,
            CreatedBy = memo.CreatedBy,
            UpdatedBy = memo.UpdatedBy,
        };
    }

    /// <summary>The save request with the kept lines in screen order; saved lines left out are deleted (SD-BR-211).</summary>
    public SaveCreditMemoRequest ToRequest(bool isNew, IEnumerable<CreditMemoLine> lines) => new(
        CustomerId ?? 0,
        DnDt ?? DateOnly.FromDateTime(DateTime.Today),
        Clean(Rep),
        Clean(Remarks),
        [.. Reasons],
        [.. lines.Select(l => l.ToRequest())],
        isNew ? null : UpdatedAt,
        TaxIncluded: isNew && !TaxIncludedChosen ? null : TaxIncluded);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// A line of the Credit Memo grid (sd.credit-memo.entry): an Inventory or Service item with a positive qty and a price that is
/// not 0 (SD-BR-201, SD-BR-202, SD-BR-207). A saved line keeps its item; its qty, price and tax code can change (SD-BR-211).
/// </summary>
public sealed class CreditMemoLine
{
    public long Id { get; set; }
    public int? Seq { get; set; }
    public long? ItemId { get; set; }
    public string? ItemCd { get; set; }
    public string? ItemName { get; set; }
    public string? Unit { get; set; }
    public decimal? DnQty { get; set; }
    public decimal? DnPrc { get; set; }
    public decimal? DnAmt { get; set; }
    public decimal? StdPrc { get; set; }

    /// <summary>Empty on a new line until picked: the API then takes the item's default (BC-BR-541~554).</summary>
    public long? TaxCodeId { get; set; }
    public string? TaxCode { get; set; }

    public bool IsSaved => Id != 0;

    /// <summary>The item of a saved line stays (SD-BR-211).</summary>
    public bool IsCellLocked(string field) => IsSaved && string.Equals(field, "itemCd", StringComparison.OrdinalIgnoreCase);

    public static CreditMemoLine From(CreditMemoLineDto line, IReadOnlyDictionary<long, string> taxCodes) => new()
    {
        Id = line.Id,
        Seq = line.Seq,
        ItemId = line.ItemId,
        ItemCd = line.ItemCd,
        ItemName = line.ItemName,
        Unit = line.Unit,
        DnQty = line.DnQty,
        DnPrc = line.DnPrc,
        DnAmt = line.DnAmt,
        StdPrc = line.StdPrc,
        TaxCodeId = line.TaxCodeId,
        TaxCode = taxCodes.GetValueOrDefault(line.TaxCodeId),
    };

    public SaveCreditMemoLineRequest ToRequest() =>
        new(IsSaved ? Id : null, ItemId ?? 0, string.IsNullOrWhiteSpace(ItemName) ? null : ItemName.Trim(), DnQty ?? 0, DnPrc ?? 0, TaxCodeId);

    /// <summary>The first screen check a line fails (SD-E-201 qty not above 0, SD-E-202 price 0), or null; the API checks the same.</summary>
    public string? Problem() => (DnQty ?? 0) <= 0 ? CreditMemoStatus.QtyCode : (DnPrc ?? 0) == 0 ? CreditMemoStatus.PriceCode : null;
}

/// <summary>Credit Memo statuses (SD-BR-204), their chips and the screen's message codes.</summary>
public static class CreditMemoStatus
{
    public const string Open = "OP";
    public const string PartlyApplied = "PA";
    public const string Closed = "CL";
    public const string Void = "VO";
    public const string QtyCode = "SD-E-201";
    public const string PriceCode = "SD-E-202";

    public static ChipKind ChipOf(string? status) => status switch
    {
        Open => ChipKind.Brand,
        PartlyApplied => ChipKind.Warn,
        Closed => ChipKind.Ok,
        _ => ChipKind.Neutral,
    };

    public static bool CanSave(CreditMemoHeader memo) => memo.IsEditable;
}

/// <summary>The number formats of the Credit Memo line columns with the document decimals.</summary>
public static class CreditMemoFormats
{
    public static IReadOnlyDictionary<string, string> Of(SalesOrderDecimals decimals) => new Dictionary<string, string>
    {
        ["dnQty"] = N(decimals.Qty),
        ["dnPrc"] = N(decimals.Price),
        ["stdPrc"] = N(decimals.Price),
        ["dnAmt"] = N(decimals.Amount),
    };

    private static string N(int decimals) => "N" + decimals.ToString(CultureInfo.InvariantCulture);
}
