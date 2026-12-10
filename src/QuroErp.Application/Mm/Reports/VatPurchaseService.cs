using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Application.Mm.Reports;

/// <summary>The lines of the KR purchase VAT report: supplier invoice dates From to To, of one vendor when VendorId is set.</summary>
public sealed record VatPurchaseFilter(DateOnly From, DateOnly To, long? VendorId);

/// <summary>Reads of the KR purchase VAT report (MM-UC-029). Every read is the signed-in company's.</summary>
public interface IVatPurchaseRepository
{
    /// <summary>
    /// The VAT lines (taxable, zero rate, exempt) of the supplier invoices and Debit Memos of the filter that are not void
    /// (MM-BR-982). Goods receipt tax is not read.
    /// </summary>
    Task<IReadOnlyList<VatPurchaseLine>> FindLinesAsync(
        VatPurchaseFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The vendor's name, or null when the company has no such vendor.</summary>
    Task<string?> FindVendorNameAsync(long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// KR purchase VAT report (MM-UC-029, MM-BR-982): per business place the taxable, zero rate and exempt supply amount and tax with
/// the deductible and non-deductible tax, and per vendor the tax invoices, all in the base currency. Read only. The screen, the CSV
/// and the PDF use these rows.
/// </summary>
public sealed class VatPurchaseService(
    IVatPurchaseRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    public async Task<VatPurchaseReportDto> ReportAsync(VatPurchaseQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = PeriodOf(query);
        var filter = new VatPurchaseFilter(from, to, query.VendorId);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var lines = await repository.FindLinesAsync(filter, companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (KRW for a KR company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Kr).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        var result = VatPurchaseReport.Build(lines, baseCurrency, rounder);
        return new(
            from, to, baseCurrency,
            [.. result.Kinds.Select(k => new VatPurchaseKindRowDto(k.BusinessPlaceId, k.BusinessPlaceName, k.BusinessRegNo, k.TaxKind, Dto(k.Amounts)))],
            Dto(result.KindTotal),
            [.. result.Vendors.Select(v => new VatPurchaseVendorRowDto(
                v.BusinessPlaceId, v.BusinessPlaceName, v.VendorId, v.BusinessRegNo, v.VName, v.InvoiceCount, v.SupplyAmt, v.TaxAmt))],
            new VatPurchaseVendorTotalDto(result.VendorInvoiceCount, result.VendorSupplyAmt, result.VendorTaxAmt));
    }

    /// <summary>The period of the query, by default the quarter of today in the company time zone (MM-BR-982).</summary>
    public (DateOnly From, DateOnly To) PeriodOf(VatPurchaseQuery query) => VatPurchaseReport.Period(query.FromDt, query.ToDt, clock.Today());

    private static VatPurchaseAmountsDto Dto(VatPurchaseAmounts a) => new(a.SupplyAmt, a.TaxAmt, a.DeductibleTaxAmt, a.NonDeductibleTaxAmt);
}
