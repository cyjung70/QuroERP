using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>The lines of the KR sales VAT report: invoice dates From to To, of one customer when CustomerId is set.</summary>
public sealed record VatSalesFilter(DateOnly From, DateOnly To, long? CustomerId);

/// <summary>Reads of the KR sales VAT report (SD-UC-050). Every read is the signed-in company's.</summary>
public interface IVatSalesRepository
{
    /// <summary>
    /// The VAT lines (taxable, zero rate, exempt) of the sales invoices and Credit Memos of the filter that are not void
    /// (SD-BR-983).
    /// </summary>
    Task<IReadOnlyList<VatSalesLine>> FindLinesAsync(
        VatSalesFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The customer's name, or null when the company has no such customer.</summary>
    Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>The report with its tax invoices (SD-BR-984), which only the CSV uses.</summary>
public sealed record VatSalesData(VatSalesReportDto Report, IReadOnlyList<VatSalesTaxInvoice> TaxInvoices);

/// <summary>
/// KR sales VAT report (SD-UC-050, SD-BR-983): per business place the taxable, zero rate and exempt supply amount and tax split into
/// sales to businesses and to individuals, and per business customer the tax invoices, all in the base currency. Read only. The
/// screen, the CSV and the PDF use these rows.
/// </summary>
public sealed class VatSalesService(
    IVatSalesRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    public async Task<VatSalesReportDto> ReportAsync(VatSalesQuery query, CancellationToken cancellationToken) =>
        (await DataAsync(query, cancellationToken)).Report;

    /// <summary>The report and its tax invoices (SD-BR-983, SD-BR-984).</summary>
    public async Task<VatSalesData> DataAsync(VatSalesQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = PeriodOf(query);
        var filter = new VatSalesFilter(from, to, query.CustomerId);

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
        var result = VatSalesReport.Build(lines, baseCurrency, rounder);
        var report = new VatSalesReportDto(
            from, to, baseCurrency,
            [.. result.Kinds.Select(k => new VatSalesKindRowDto(k.BusinessPlaceId, k.BusinessPlaceName, k.BusinessRegNo, k.TaxKind, Dto(k.Amounts)))],
            Dto(result.KindTotal),
            [.. result.Customers.Select(c => new VatSalesCustomerRowDto(
                c.BusinessPlaceId, c.BusinessPlaceName, c.CustomerId, c.BusinessRegNo, c.CName, c.InvoiceCount, c.SupplyAmt, c.TaxAmt))],
            new VatSalesCustomerTotalDto(result.CustomerInvoiceCount, result.CustomerSupplyAmt, result.CustomerTaxAmt));
        return new VatSalesData(report, result.TaxInvoices);
    }

    /// <summary>The period of the query, by default the quarter of today in the company time zone (SD-BR-983).</summary>
    public (DateOnly From, DateOnly To) PeriodOf(VatSalesQuery query) => VatSalesReport.Period(query.FromDt, query.ToDt, clock.Today());

    private static VatSalesAmountsDto Dto(VatSalesAmounts a) =>
        new(a.SupplyAmt, a.TaxAmt, a.BusinessSupplyAmt, a.BusinessTaxAmt, a.IndividualSupplyAmt, a.IndividualTaxAmt);
}
