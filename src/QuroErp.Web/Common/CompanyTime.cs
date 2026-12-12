using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;

namespace QuroErp.Web.Common;

/// <summary>
/// The one place the web turns an API time (UTC) into what the user sees: the company time zone (timeZone of
/// GET /api/bc/localization) in the user's language format. Never the server or browser time zone
/// (localization.md "시간대", BC-BR-318).
/// </summary>
/// <param name="readTimeZone">Reads the company time zone (an IANA name).</param>
/// <param name="readCompany">
/// The signed-in company (TASK-CORE-091): each company has its own zone, cached for every user of that company. Null reads one
/// zone for everybody (tests).
/// </param>
public sealed class CompanyTime(
    Func<CancellationToken, Task<string>> readTimeZone, IMemoryCache cache, Func<Task<long?>>? readCompany = null)
{
    private const string CacheKeyPrefix = "quro:company-time-zone:";
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(10);

    /// <summary>The time zone of the signed-in company, cached for every user of the company. UTC while the API cannot answer.</summary>
    public async Task<TimeZoneInfo> GetZoneAsync(CancellationToken cancellationToken)
    {
        var cacheKey = await CacheKeyAsync();
        if (cache.TryGetValue(cacheKey, out TimeZoneInfo? zone) && zone is not null)
        {
            return zone;
        }
        try
        {
            zone = Find(await readTimeZone(cancellationToken));
        }
        catch (Exception e) when (e is HttpRequestException or ApiProblemException or System.Text.Json.JsonException)
        {
            return TimeZoneInfo.Utc;
        }
        cache.Set(cacheKey, zone, CacheFor);
        return zone;
    }

    /// <summary>Forgets the cached time zone of the signed-in company, after the company screen saved a new one.</summary>
    public async Task ResetAsync() => cache.Remove(await CacheKeyAsync());

    private async Task<string> CacheKeyAsync() =>
        CacheKeyPrefix + ((readCompany is null ? null : await readCompany())?.ToString(CultureInfo.InvariantCulture) ?? "-");

    /// <summary>
    /// The time in the zone, in the user language's fixed date and time patterns (<see cref="DisplayCulture"/>):
    /// ko 2026-10-30 오전 9:00, en 10/30/2026 9:00 AM.
    /// </summary>
    /// <param name="culture">The display culture, e.g. with the company date format (<see cref="CompanyDateFormat"/>).</param>
    public static string Format(DateTimeOffset at, TimeZoneInfo zone, CultureInfo? culture = null) =>
        DisplayCulture.FormatDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime, culture);

    /// <summary>
    /// IANA time zones the system knows, for the company time zone dropdown (BC-BR-318): code = IANA name,
    /// name = "(UTC+09:00) Asia/Seoul", ordered by standard offset and name.
    /// </summary>
    public static IReadOnlyList<CodeItemDto> TimeZoneOptions => Options.Value;

    private static readonly Lazy<IReadOnlyList<CodeItemDto>> Options = new(() =>
        [.. TimeZoneInfo.GetSystemTimeZones()
            .Select(z => z.HasIanaId ? z.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(z.Id, out var iana) ? iana : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Select(id => (Id: id, Offset: TimeZoneInfo.FindSystemTimeZoneById(id).BaseUtcOffset))
            .OrderBy(z => z.Offset).ThenBy(z => z.Id, StringComparer.Ordinal)
            .Select(z => new CodeItemDto(z.Id, $"(UTC{(z.Offset < TimeSpan.Zero ? "-" : "+")}{z.Offset:hh\\:mm}) {z.Id}"))]);

    /// <summary>The zone of an IANA name; UTC for a name the system does not know.</summary>
    public static TimeZoneInfo Find(string? timeZone) =>
        timeZone is not null && TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var zone) ? zone : TimeZoneInfo.Utc;

    /// <summary>The host's instance: the time zone comes from the localization API with the user's token.</summary>
    public static CompanyTime Create(IServiceProvider services) =>
        new(async cancellationToken => (await services.GetRequiredService<LocalizationApiClient>()
                .GetAsync(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, cancellationToken)).TimeZone,
            services.GetRequiredService<IMemoryCache>(),
            () => services.GetRequiredService<AccessTokenProvider>().GetCompanyIdAsync());
}
