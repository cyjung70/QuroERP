using QuroErp.Application.Common;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>
/// AR status report (SD-UC-034): the invoices and Credit Memos with a balance on the as-of date, by currency, bucket, age and
/// customer, with a total per currency and in the base currency (SD-BR-801, SD-BR-802, SD-BR-804, SD-BR-821). It reads the same
/// documents and conditions as the AR aging report. Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class ArStatusService(ArAgingService aging)
{
    /// <summary>The open documents per currency.</summary>
    /// <exception cref="BadRequestException">SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<ArStatusReportDto> LinesAsync(ArStatusQuery query, CancellationToken cancellationToken)
    {
        var conditions = new ArAgingQuery { CurDt = query.CurDt, Days = query.Days, CurrencyCode = query.CurrencyCode };
        var (asOf, days) = aging.ConditionsOf(conditions);
        var (documents, clearings, baseCurrency, rounder) =
            await aging.ReadAsync(ArAgingService.FilterOf(conditions, asOf, detail: false), cancellationToken);
        var result = ArStatusReport.Lines(documents, clearings, asOf, days, baseCurrency, rounder);
        return new(asOf, days, baseCurrency,
            [.. result.Rows.Select(r => new ArStatusRowDto(
                r.DocumentId, r.Bucket, r.Type, r.DnDt, r.DnNo, r.CustomerId, r.CustomerName, r.DueDt, r.Aging, r.CurrencyCode, r.TotAmt,
                r.BalAmt))],
            [.. result.CurrencyTotals.Select(Dto)], Dto(result.BaseTotal));
    }

    private static ArStatusTotalDto Dto(ArStatusTotal t) => new(t.CurrencyCode, t.TotAmt, t.BalAmt);
}
