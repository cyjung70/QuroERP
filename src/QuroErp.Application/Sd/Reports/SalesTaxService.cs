using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>The lines of the US Sales Tax report: invoice and Credit Memo dates From to To.</summary>
public sealed record SalesTaxFilter(DateOnly From, DateOnly To);

/// <summary>Reads of the US Sales Tax report (SD-UC-049). Every read is the signed-in company's.</summary>
public interface ISalesTaxRepository
{
    /// <summary>
    /// The Sales Tax lines (taxable and exempt) of the invoices and Credit Memos of the filter that are not void (SD-BR-982), with
    /// the tax area of each line's tax code.
    /// </summary>
    Task<IReadOnlyList<SalesTaxLine>> FindLinesAsync(
        SalesTaxFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The tax area's code and name, or null when the company has no such tax area.</summary>
    Task<string?> FindTaxAreaNameAsync(long taxAreaId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// US Sales Tax report (SD-UC-049, SD-BR-982): per state, tax area and exemption certificate the taxable sales, exempt sales and
/// tax of the invoices (+) and Credit Memos (−) by invoice date, void ones left out, in the base currency (SD-BR-981). Read only.
/// The screen and the PDF use these rows.
/// </summary>
public sealed class SalesTaxService(
    ISalesTaxRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    public async Task<SalesTaxReportDto> ReportAsync(SalesTaxQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = PeriodOf(query);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var lines = await repository.FindLinesAsync(new SalesTaxFilter(from, to), companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD for a US company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        var rows = SalesTaxReport.Build(lines, query.StateCode, query.TaxAreaId, baseCurrency, rounder)
            .Select(r => new SalesTaxRowDto(
                r.StateCode, r.TaxAreaId, r.TaxAreaCode, r.TaxAreaName, r.TaxExemptionCertNo, r.TaxableAmt, r.ExemptAmt, r.TaxAmt))
            .ToList();
        return new(
            from, to, baseCurrency, rows,
            new SalesTaxTotalDto(rows.Sum(r => r.TaxableAmt), rows.Sum(r => r.ExemptAmt), rows.Sum(r => r.TaxAmt)));
    }

    /// <summary>The invoice date period of the query: the given dates, by default this month to today (SD-BR-982).</summary>
    public (DateOnly From, DateOnly To) PeriodOf(SalesTaxQuery query) => SalesTaxReport.Period(query.FromDt, query.ToDt, clock.Today());
}
