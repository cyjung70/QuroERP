using System.Text.RegularExpressions;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Bc.Companies;

/// <summary>Company values the company screen saves (bc_company). Blank text is null.</summary>
public sealed record CompanyFields(
    string? Name, string? Billto, string? Shipto, string? Contact, string? TelNo, string? FaxNo, string? Represent, string? Email,
    string? CountryCode, string? BaseCurrencyCode, string? DefaultLangCode,
    string? TimeZone, string? DefaultBillingFlow);

/// <summary>
/// Company rules BC-BR-302, 303, 313, 316 and 318. Master data checks (currency, language) and trading checks are the caller's.
/// Tax invoice supplier values are the business place's (BC-BR-315, BC-BR-320).
/// </summary>
public static partial class CompanyRules
{
    /// <summary>BC-BR-301: company code missing or badly formed (400, arg: property name), or already used (409, arg: code).</summary>
    public const string InvalidCodeCode = "BC-E-301";

    public const string CodeField = "CompanyCode";

    /// <summary>BC-BR-301: at most 10 characters.</summary>
    public const int CodeMaxLength = 10;

    /// <summary>Name missing or too long. Arg: property name.</summary>
    public const string InvalidNameCode = "BC-E-302";

    /// <summary>A text field too long or a bad email. Arg: property name.</summary>
    public const string InvalidFieldCode = "BC-E-303";

    /// <summary>Base currency not in use (422) or changed after trading started (409). Arg: currency code.</summary>
    public const string BaseCurrencyCode = "BC-E-312";

    /// <summary>Country not supported (400) or changed after trading started (409). Arg: country code.</summary>
    public const string CountryCode = "BC-E-313";

    /// <summary>Default language not in use. Arg: language code.</summary>
    public const string DefaultLanguageCode = "BC-E-314";

    /// <summary>BC-BR-316: unknown default billing flow (422). Arg: billing flow.</summary>
    public const string BillingFlowCode = "BC-E-316";

    /// <summary>Time zone is not a known IANA name (400). Arg: time zone.</summary>
    public const string TimeZoneCode = "BC-E-318";

    /// <summary>
    /// BC-BR-439: the company API was sent a value the localization setting changes (default language, time zone) (400).
    /// Arg: property name.
    /// </summary>
    public const string LocalizationFieldCode = "BC-E-439";

    /// <summary>BC-BR-316: saving a shipment makes its invoice too (default).</summary>
    public const string ShipAndBill = "SHIP_AND_BILL";

    /// <summary>BC-BR-316: the invoice is made separately after the shipment.</summary>
    public const string ShipThenBill = "SHIP_THEN_BILL";

    /// <summary>BC-BR-316: the invoice is made first and the shipment follows.</summary>
    public const string BillThenShip = "BILL_THEN_SHIP";

    /// <summary>BC-BR-316: the default billing flow values, in screen order.</summary>
    public static IReadOnlyList<string> BillingFlows { get; } = [ShipAndBill, ShipThenBill, BillThenShip];

    public const string Korea = "KR";

    public const int NameMaxLength = 40;

    /// <summary>BC-BR-313: MVP countries.</summary>
    public static readonly IReadOnlySet<string> Countries = new HashSet<string>(StringComparer.Ordinal) { "US", Korea };

    // BC-BR-303 lengths
    private static readonly (string Field, Func<CompanyFields, string?> Value, int MaxLength)[] Lengths =
    [
        (nameof(CompanyFields.Billto), f => f.Billto, 200),
        (nameof(CompanyFields.Shipto), f => f.Shipto, 200),
        (nameof(CompanyFields.Contact), f => f.Contact, 40),
        (nameof(CompanyFields.TelNo), f => f.TelNo, 20),
        (nameof(CompanyFields.FaxNo), f => f.FaxNo, 20),
        (nameof(CompanyFields.Represent), f => f.Represent, 30),
        (nameof(CompanyFields.Email), f => f.Email, 30),
    ];

    /// <summary>
    /// Trims text (blank → null) and upper-cases the codes, then checks name, lengths, email and default billing flow.
    /// The country itself is checked with <see cref="Countries"/>.
    /// </summary>
    /// <exception cref="DomainException">BC-E-302 or 303 with the property name; BC-E-316 with the billing flow.</exception>
    public static CompanyFields Normalize(CompanyFields fields)
    {
        var normalized = new CompanyFields(
            Clean(fields.Name), Clean(fields.Billto), Clean(fields.Shipto), Clean(fields.Contact), Clean(fields.TelNo), Clean(fields.FaxNo),
            Clean(fields.Represent), Clean(fields.Email),
            Clean(fields.CountryCode)?.ToUpperInvariant(), Clean(fields.BaseCurrencyCode)?.ToUpperInvariant(),
            Clean(fields.DefaultLangCode)?.ToLowerInvariant(), Clean(fields.TimeZone), Clean(fields.DefaultBillingFlow)?.ToUpperInvariant() ?? ShipAndBill);

        if (normalized.Name is null || normalized.Name.Length > NameMaxLength)
        {
            throw new DomainException(InvalidNameCode, nameof(CompanyFields.Name));
        }
        foreach (var (field, value, maxLength) in Lengths)
        {
            if (value(normalized)?.Length > maxLength)
            {
                throw new DomainException(InvalidFieldCode, field);
            }
        }
        if (normalized.Email is { } email && !EmailAddress.IsValid(email))
        {
            throw new DomainException(InvalidFieldCode, nameof(CompanyFields.Email));
        }
        if (normalized.DefaultBillingFlow is not (ShipAndBill or ShipThenBill or BillThenShip))
        {
            throw new DomainException(BillingFlowCode, normalized.DefaultBillingFlow ?? "");
        }
        return normalized;
    }

    /// <summary>BC-BR-301: trimmed and upper-cased; 1~10 upper-case letters, digits, '-' or '_'.</summary>
    /// <exception cref="DomainException">BC-E-301 with CompanyCode.</exception>
    public static string NormalizeCode(string? companyCode)
    {
        var code = companyCode?.Trim().ToUpperInvariant() ?? "";
        if (code.Length is 0 or > CodeMaxLength || !CodePattern().IsMatch(code))
        {
            throw new DomainException(InvalidCodeCode, CodeField);
        }
        return code;
    }

    /// <summary>
    /// BC-BR-318: an IANA time zone name the system knows, e.g. America/New_York. Windows names such as
    /// "Korea Standard Time" are not IANA names and are refused.
    /// </summary>
    public static bool IsKnownTimeZone(string? timeZone) =>
        !string.IsNullOrWhiteSpace(timeZone)
        && TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var zone)
        && zone.HasIanaId;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex("^[A-Z0-9_-]+$")]
    private static partial Regex CodePattern();
}
