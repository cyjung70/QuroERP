using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>The documents of the open balance report: one customer's, of one document currency when CurrencyCode is set.</summary>
public sealed record OpenBalanceFilter(long CustomerId, string? CurrencyCode);

/// <summary>Reads of the open balance report (SD-UC-041). Every read is the signed-in company's.</summary>
public interface IOpenBalanceRepository
{
    /// <summary>The customer's name, or null when the company has no such customer.</summary>
    Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The customer's invoices and Credit Memos, not void, with a current balance (SD-BR-809).</summary>
    Task<IReadOnlyList<OpenBalanceInvoice>> FindDocumentsAsync(
        OpenBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Every clearing line of those documents: receipt lines (amount and discount), Credit Memos applied to an invoice and a Credit
    /// Memo's own applied amounts (SD-BR-809).
    /// </summary>
    Task<IReadOnlyList<OpenBalanceClearing>> FindClearingsAsync(
        OpenBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Open balance report (SD-UC-041): one customer's invoices and Credit Memos with a current balance, by currency and document date,
/// with total, payment, discount, applied credit and balance, a total per currency and in the base currency (SD-BR-809,
/// SD-BR-821). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class OpenBalanceService(
    IOpenBalanceRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public const string RequiredCode = "Common-E-005";
    public const string NotFoundCode = "Common-E-006";

    /// <exception cref="BadRequestException">Common-E-005 without a customer.</exception>
    /// <exception cref="NotFoundException">Common-E-006 when the company has no such customer.</exception>
    public async Task<OpenBalanceReportDto> ReportAsync(OpenBalanceQuery query, CancellationToken cancellationToken)
    {
        var customerId = query.CustomerId ?? throw new BadRequestException(RequiredCode, nameof(OpenBalanceQuery.CustomerId));
        var filter = new OpenBalanceFilter(customerId, CurrencyOf(query));

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var name = await repository.FindCustomerNameAsync(customerId, companyId, tx, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, customerId);
        var documents = await repository.FindDocumentsAsync(filter, companyId, tx, cancellationToken);
        var clearings = documents.Count == 0 ? [] : await repository.FindClearingsAsync(filter, companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        var result = OpenBalanceReport.Build(documents, clearings, baseCurrency, rounder);
        return new(customerId, name, baseCurrency,
            [.. result.Rows.Select(r => new OpenBalanceRowDto(r.DocumentId, r.Type, r.DnNo, r.DnDt, r.CurrencyCode, Dto(r.Amounts)))],
            [.. result.CurrencyTotals.Select(t => new OpenBalanceCurrencyTotalDto(t.CurrencyCode, Dto(t.Amounts)))], Dto(result.BaseTotal));
    }

    /// <summary>The currency condition, upper case, or null for every currency.</summary>
    public static string? CurrencyOf(OpenBalanceQuery query) =>
        string.IsNullOrWhiteSpace(query.CurrencyCode) ? null : query.CurrencyCode.Trim().ToUpperInvariant();

    private static OpenBalanceAmountsDto Dto(OpenBalanceAmounts a) => new(a.TotAmt, a.PayAmt, a.DcAmt, a.CreditAmt, a.BalAmt);
}
