using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Application.Mm.Reports;

/// <summary>Reads of the AP status report (MM-UC-022). Every read is the signed-in company's.</summary>
public interface IApStatusRepository
{
    /// <summary>The supplier invoices and Debit Memos dated on or before asOf, not void (MM-BR-971).</summary>
    Task<IReadOnlyList<ApStatusDocument>> FindDocumentsAsync(DateOnly asOf, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The payment lines dated on or before asOf of those documents (MM-BR-971).</summary>
    Task<IReadOnlyList<ApStatusClearing>> FindClearingsAsync(DateOnly asOf, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// AP status report (MM-UC-022): the supplier invoices with a balance on the as-of date, by currency, age and vendor, with a total
/// per currency and in the base currency (MM-BR-971, MM-BR-972, MM-BR-974, MM-BR-981). Read only. The screen and the PDF use these
/// rows.
/// </summary>
public sealed class ApStatusService(
    IApStatusRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The open documents per currency.</summary>
    /// <exception cref="BadRequestException">SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<ApStatusReportDto> LinesAsync(ApStatusQuery query, CancellationToken cancellationToken)
    {
        var asOf = query.CurDt ?? clock.Today();
        var days = ApStatusReport.DaysOf(query.Days)
            ?? throw new BadRequestException(ApStatusReport.DaysOutOfRangeCode, ApStatusReport.MinDays, ApStatusReport.MaxDays);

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
        var result = ApStatusReport.Lines(documents, clearings, asOf, days, baseCurrency, rounder);
        return new(asOf, days, baseCurrency,
            [.. result.Rows.Select(r => new ApStatusRowDto(
                r.DocumentId, r.Bucket, r.Type, r.InvoiceDt, r.InvoiceNo, r.VendorId, r.VendorName, r.RefNo, r.DueDt, r.Aging,
                r.CurrencyCode, r.TotAmt, r.BalAmt))],
            [.. result.CurrencyTotals.Select(Dto)], Dto(result.BaseTotal));
    }

    private static ApStatusTotalDto Dto(ApStatusTotal t) => new(t.CurrencyCode, t.TotAmt, t.BalAmt);
}
