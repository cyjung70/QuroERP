using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Application.Mm.Reports;

/// <summary>Reads of the AP aging report (MM-UC-021). Every read is the signed-in company's.</summary>
public interface IApAgingRepository
{
    /// <summary>The supplier invoices and Debit Memos dated on or before asOf, not void (MM-BR-971).</summary>
    Task<IReadOnlyList<ApAgingDocument>> FindDocumentsAsync(DateOnly asOf, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The payment lines dated on or before asOf of those documents (MM-BR-971).</summary>
    Task<IReadOnlyList<ApClearing>> FindClearingsAsync(DateOnly asOf, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// AP aging report (MM-UC-021): per document currency and vendor the total, paid and as-of balance with the aging buckets, a total
/// per currency and in the base currency (MM-BR-971 to MM-BR-973, MM-BR-981). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class ApAgingService(
    IApAgingRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The vendors per currency.</summary>
    /// <exception cref="BadRequestException">SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<ApAgingReportDto> SummaryAsync(ApAgingQuery query, CancellationToken cancellationToken)
    {
        var asOf = query.CurDt ?? clock.Today();
        var days = ApAgingReport.DaysOf(query.Days)
            ?? throw new BadRequestException(ApAgingReport.DaysOutOfRangeCode, ApAgingReport.MinDays, ApAgingReport.MaxDays);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var documents = await repository.FindDocumentsAsync(asOf, companyId, tx, cancellationToken);
        var clearings = documents.Count == 0 ? [] : await repository.FindClearingsAsync(asOf, companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        var result = ApAgingReport.Summarize(documents, clearings, asOf, days, baseCurrency, rounder);
        return new(asOf, days, baseCurrency,
            [.. result.Rows.Select(r => new ApAgingRowDto(r.VendorId, r.VendorName, r.CurrencyCode, Dto(r.Amounts)))],
            [.. result.CurrencyTotals.Select(t => new ApAgingCurrencyTotalDto(t.CurrencyCode, Dto(t.Amounts)))], Dto(result.BaseTotal));
    }

    private static ApAgingAmountsDto Dto(ApAgingAmounts a) =>
        new(a.ApAmt, a.ClosedAmt, a.BalAmt, a.CurAmt, a.OneAmt, a.TwoAmt, a.ThreeAmt, a.FourAmt);
}
