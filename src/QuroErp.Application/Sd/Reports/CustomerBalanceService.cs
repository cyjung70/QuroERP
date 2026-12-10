using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>
/// The documents of the customer balance report: invoices and Credit Memos dated on or before AsOf, not void, of customers whose
/// name starts with CName (upper case) when set, of one document currency when CurrencyCode is set and of the customers listed when
/// CustomerIds is set.
/// </summary>
public sealed record CustomerBalanceFilter(DateOnly AsOf, string? CName, string? CurrencyCode, IReadOnlyList<long>? CustomerIds);

/// <summary>Reads of the customer balance report (SD-UC-035, SD-UC-036). Every read is the signed-in company's.</summary>
public interface ICustomerBalanceRepository
{
    /// <summary>The invoices and Credit Memos of the filter (SD-BR-801).</summary>
    Task<IReadOnlyList<ArAgingDocument>> FindDocumentsAsync(
        CustomerBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The clearing lines dated on or before AsOf of those documents: receipt lines with their discount, Credit Memos applied to an
    /// invoice and a Credit Memo's own applied amounts (SD-BR-801, SD-BR-257).
    /// </summary>
    Task<IReadOnlyList<CustomerBalanceClearing>> FindClearingsAsync(
        CustomerBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The names of the company's customers among the ids, by name.</summary>
    Task<IReadOnlyList<string>> FindCustomerNamesAsync(
        IReadOnlyList<long> customerIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Customer balance report (SD-UC-035) and its detail (SD-UC-036): per document currency and customer the as-of balance, or per
/// document the total, receipts, discounts, credit, balance and the customer's running balance, with a total per currency and in
/// the base currency (SD-BR-801, SD-BR-805, SD-BR-821). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class CustomerBalanceService(
    ICustomerBalanceRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The customers per currency, at most Rows of them.</summary>
    public async Task<CustomerBalanceReportDto<CustomerBalanceRowDto>> SummaryAsync(CustomerBalanceQuery query, CancellationToken cancellationToken)
    {
        var asOf = AsOfOf(query);
        var (documents, clearings, baseCurrency, rounder) = await ReadAsync(FilterOf(query, asOf, detail: false), cancellationToken);
        var result = CustomerBalanceReport.Summarize(
            documents, clearings, asOf, CustomerBalanceReport.RowsOf(query.Rows), baseCurrency, rounder);
        return new(asOf, baseCurrency,
            [.. result.Rows.Select(r => new CustomerBalanceRowDto(r.CustomerId, r.CustomerName, r.CurrencyCode, Dto(r.Amounts)))],
            Totals(result.CurrencyTotals), Dto(result.BaseTotal));
    }

    /// <summary>The documents with a balance of the picked customers, or of every customer of the conditions.</summary>
    public async Task<CustomerBalanceReportDto<CustomerBalanceDetailRowDto>> DetailAsync(
        CustomerBalanceQuery query, CancellationToken cancellationToken)
    {
        var asOf = AsOfOf(query);
        var (documents, clearings, baseCurrency, rounder) = await ReadAsync(FilterOf(query, asOf, detail: true), cancellationToken);
        var result = CustomerBalanceReport.Detail(documents, clearings, asOf, baseCurrency, rounder);
        return new(asOf, baseCurrency,
            [.. result.Rows.Select(d => new CustomerBalanceDetailRowDto(
                d.DocumentId, d.CustomerId, d.CustomerName, d.Type, d.DnNo, d.DnDt, d.CurrencyCode, Dto(d.Amounts), d.CumAmt))],
            Totals(result.CurrencyTotals), Dto(result.BaseTotal));
    }

    /// <summary>The as-of date of the query, today in the company time zone by default.</summary>
    public DateOnly AsOfOf(CustomerBalanceQuery query) => query.ToDt ?? clock.Today();

    /// <summary>The customer name start as searched: trimmed and in upper case, null when empty.</summary>
    public static string? NameOf(CustomerBalanceQuery query) =>
        string.IsNullOrWhiteSpace(query.CName) ? null : query.CName.Trim().ToUpperInvariant();

    /// <summary>The currency as searched: trimmed and in upper case, null for every currency.</summary>
    public static string? CurrencyOf(CustomerBalanceQuery query) =>
        string.IsNullOrWhiteSpace(query.CurrencyCode) ? null : query.CurrencyCode.Trim().ToUpperInvariant();

    /// <summary>The detail's customers, distinct; null when none are given.</summary>
    public static IReadOnlyList<long>? CustomersOf(CustomerBalanceQuery query) =>
        query.CustomerIds is { Length: > 0 } ids ? [.. ids.Distinct()] : null;

    private static CustomerBalanceFilter FilterOf(CustomerBalanceQuery query, DateOnly asOf, bool detail) =>
        new(asOf, NameOf(query), CurrencyOf(query), detail ? CustomersOf(query) : null);

    private static CustomerBalanceAmountsDto Dto(CustomerBalanceAmounts a) => new(a.TotAmt, a.RcptAmt, a.DcAmt, a.CreditAmt, a.BalAmt);

    private static List<CustomerBalanceCurrencyTotalDto> Totals(IEnumerable<CustomerBalanceCurrencyTotal> totals) =>
        [.. totals.Select(t => new CustomerBalanceCurrencyTotalDto(t.CurrencyCode, Dto(t.Amounts)))];

    private async Task<(IReadOnlyList<ArAgingDocument>, IReadOnlyList<CustomerBalanceClearing>, string, IAmountRounder)> ReadAsync(
        CustomerBalanceFilter filter, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var documents = await repository.FindDocumentsAsync(filter, companyId, tx, cancellationToken);
        var clearings = documents.Count == 0 ? [] : await repository.FindClearingsAsync(filter, companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        return (documents, clearings, baseCurrency, rounder);
    }
}
