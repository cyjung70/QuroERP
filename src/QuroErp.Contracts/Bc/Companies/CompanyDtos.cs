using System.Text.Json.Serialization;
using QuroErp.Contracts.Common;

namespace QuroErp.Contracts.Bc.Companies;

/// <summary>
/// The company (BC-UC-007, BC-BR-301). HasLogo says whether GET logo returns an image. The registration number, business type and
/// item are the business place's (BC-BR-315).
/// </summary>
/// <param name="TimeZone">IANA name of the company time zone (BC-BR-318).</param>
/// <param name="DefaultBillingFlow">New customers' default billing flow: SHIP_AND_BILL, SHIP_THEN_BILL or BILL_THEN_SHIP (BC-BR-316).</param>
public sealed record CompanyDto(
    string Name, string? Billto, string? Shipto, string? Contact, string? TelNo, string? FaxNo, string? Represent, string? Email,
    string CountryCode, string BaseCurrencyCode, string DefaultLangCode,
    string TimeZone, string DefaultBillingFlow, bool HasLogo, DateTimeOffset CreatedAt, string CreatedBy, DateTimeOffset UpdatedAt, string UpdatedBy)
    : AuditInfo(CreatedAt, CreatedBy, UpdatedAt, UpdatedBy)
{
    /// <summary>The signed-in company's code (BC-BR-301), read only: a save does not change it (TASK-CORE-094).</summary>
    public string CompanyCode { get; init; } = "";
}

/// <summary>
/// PUT body. Unknown properties are rejected with 400, so the close month (BC-BR-307), logo and other settings
/// cannot be changed through it.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateCompanyRequest(
    string? Name, string? Billto, string? Shipto, string? Contact, string? TelNo, string? FaxNo, string? Represent, string? Email,
    string? CountryCode, string? BaseCurrencyCode, string? DefaultLangCode,
    string? TimeZone, string? DefaultBillingFlow, DateTimeOffset UpdatedAt);

/// <summary>A row of the company list on the company management area (BC-BR-301, TASK-CORE-101).</summary>
/// <param name="Active">The company is in use; the list shows companies not in use too (BC-BR-323).</param>
public sealed record CompanySummaryDto(long Id, string CompanyCode, string Name, string CountryCode, bool Active = true);

/// <summary>
/// POST body of a new company (BC-BR-301). Base currency, default language and time zone are the country's when empty. Unknown
/// properties are rejected with 400.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateCompanyRequest(
    string? CompanyCode, string? Name, string? CountryCode, string? BaseCurrencyCode, string? DefaultLangCode, string? TimeZone,
    string? AdminUserId);

/// <summary>The new company and its first admin's temporary password, which is shown once and must be changed at first sign-in.</summary>
public sealed record CompanyCreatedDto(long Id, string AdminTempPassword);
