using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// The documents of 2026-12-05 for the daily report API tests: an invoice and a Credit Memo of ALPHA TRADING, a goods receipt and a
/// payment of ACME SUPPLY and a receipt of ALPHA TRADING. Any other day has none. The SQL is covered by DailyReportRepositoryTests on
/// real PostgreSQL; this keeps the last day it is asked for.
/// </summary>
public sealed class InMemoryDailyReportRepository : IDailyReportRepository
{
    public static readonly DateOnly Day = new(2026, 12, 5);

    private static readonly DailyTransaction[] Documents =
    [
        new("CR", 31, "CR0000001", 10, "ALPHA TRADING", "USD", 150m),
        new("PY", 41, "AP0000001", 7, "ACME SUPPLY", "USD", 300m),
        new("GR", 51, "GR0000001", 7, "ACME SUPPLY", "USD", 450m),
        new("CM", 12, "CM0000001", 10, "ALPHA TRADING", "USD", -30m),
        new("IV", 11, "DN0000001", 10, "ALPHA TRADING", "USD", 500m),
    ];

    /// <summary>The day of the last read.</summary>
    public DateOnly? LastDay { get; private set; }

    public Task<IReadOnlyList<DailyTransaction>> FindAsync(
        DateOnly day, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastDay = day;
        return Task.FromResult<IReadOnlyList<DailyTransaction>>(day == Day ? Documents : []);
    }
}
