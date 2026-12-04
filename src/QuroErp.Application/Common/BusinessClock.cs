using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Application.Common;

/// <summary>
/// Business date and shown times in the company time zone (BC-BR-318, localization.md "시간대"). Business code asks this
/// clock for today instead of DateTime.Today, TimeProvider.GetLocalNow() or TimeZoneInfo.Local.
/// </summary>
public interface IBusinessClock
{
    /// <summary>The company time zone.</summary>
    TimeZoneInfo TimeZone { get; }

    /// <summary>Today in the company time zone.</summary>
    DateOnly Today();

    /// <summary>A time (stored and compared in UTC) as the company time zone shows it, e.g. for a message.</summary>
    DateTimeOffset ToCompanyTime(DateTimeOffset at);

    /// <summary>Forgets the cached time zone, after the company was saved; the next call reads it again.</summary>
    void Reset();
}

/// <summary>
/// The time zone of each company, read once per company and again only after <see cref="Reset"/>, so the clock stays
/// synchronous (TASK-CORE-091). One instance serves every request of the host.
/// </summary>
/// <param name="loadTimeZone">
/// Reads bc_company.time_zone of the company; null company means the request has none yet (the sign-in request), which reads
/// the first company. Returns null when there is no such company (the US default applies).
/// </param>
public sealed class CompanyTimeZones(Func<long?, string?> loadTimeZone)
{
    // Key 0: the request without a company
    private readonly ConcurrentDictionary<long, TimeZoneInfo> _zones = new();

    public TimeZoneInfo Get(long? companyId) =>
        _zones.GetOrAdd(companyId ?? 0, _ => TimeZoneInfo.FindSystemTimeZoneById(
            loadTimeZone(companyId) ?? CountryProfiles.Get(CountryProfiles.Us).DefaultTimeZone));

    /// <summary>Forgets the zone of the company, and the zone of the request without a company, which may be the same row.</summary>
    public void Reset(long? companyId)
    {
        _zones.TryRemove(companyId ?? 0, out _);
        _zones.TryRemove(0, out _);
    }

    /// <summary>The host's instance: the time zone comes from the company row through a scope of its own.</summary>
    public static CompanyTimeZones Create(IServiceProvider services) =>
        new(companyId => ReadTimeZone(services.GetRequiredService<IServiceScopeFactory>(), companyId));

    // Read rarely (first request of a company and after a company save), so blocking on the async repository is acceptable
    private static string? ReadTimeZone(IServiceScopeFactory scopes, long? companyId)
    {
        using var scope = scopes.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWorkFactory>();
        var localization = scope.ServiceProvider.GetRequiredService<ILocalizationRepository>();
        return Task.Run(async () =>
        {
            await using var uow = await unitOfWork.BeginAsync(CancellationToken.None);
            var timeZone = await localization.FindTimeZoneAsync(companyId, uow.Transaction, CancellationToken.None);
            await uow.CommitAsync(CancellationToken.None);
            return timeZone;
        }).GetAwaiter().GetResult();
    }
}

/// <summary>
/// Wraps TimeProvider and uses the time zone of the request's company (TASK-CORE-091), cached by <see cref="CompanyTimeZones"/>.
/// A request without a company yet (sign-in) uses the first company until sign-in knows the company (TASK-CORE-092).
/// </summary>
public sealed class BusinessClock : IBusinessClock
{
    private readonly TimeProvider _time;
    private readonly CompanyTimeZones _zones;
    private readonly Func<long?> _companyId;

    /// <summary>The clock of a request: the company comes from the request.</summary>
    public BusinessClock(TimeProvider time, CompanyTimeZones zones, ICompanyContext company)
        : this(time, zones, () => company.CompanyIdOrNull)
    {
    }

    /// <summary>A clock of one company, for tests and tools.</summary>
    /// <param name="loadTimeZone">Reads bc_company.time_zone; null when there is no company yet (the US default applies).</param>
    public BusinessClock(TimeProvider time, Func<string?> loadTimeZone)
        : this(time, new CompanyTimeZones(_ => loadTimeZone()), () => null)
    {
    }

    private BusinessClock(TimeProvider time, CompanyTimeZones zones, Func<long?> companyId)
    {
        _time = time;
        _zones = zones;
        _companyId = companyId;
    }

    public TimeZoneInfo TimeZone => _zones.Get(_companyId());

    public DateOnly Today() => DateOnly.FromDateTime(ToCompanyTime(_time.GetUtcNow()).DateTime);

    public DateTimeOffset ToCompanyTime(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, TimeZone);

    public void Reset() => _zones.Reset(_companyId());
}
