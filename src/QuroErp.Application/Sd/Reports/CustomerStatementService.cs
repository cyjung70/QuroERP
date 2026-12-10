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
/// The documents of the customer statement report: invoices and Credit Memos dated on or before ToDt, not void, of customers whose
/// name starts with CName (upper case) when set, of one document currency when CurrencyCode is set and of the customers listed when
/// CustomerIds is set.
/// </summary>
public sealed record CustomerStatementFilter(DateOnly ToDt, string? CName, string? CurrencyCode, IReadOnlyList<long>? CustomerIds);

/// <summary>Reads of the customer statement report (SD-UC-038, SD-UC-039). Every read is the signed-in company's.</summary>
public interface ICustomerStatementRepository
{
    /// <summary>The invoices and Credit Memos of the filter (SD-BR-801).</summary>
    Task<IReadOnlyList<ArAgingDocument>> FindDocumentsAsync(
        CustomerStatementFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The clearing lines dated on or before ToDt of those documents: receipt lines with their discount, receipt number, method and
    /// reference; Credit Memos applied to an invoice with the Credit Memo number; a Credit Memo's own applied amounts with the invoice
    /// number (SD-BR-801, SD-BR-257, SD-BR-807).
    /// </summary>
    Task<IReadOnlyList<CustomerStatementClearing>> FindClearingsAsync(
        CustomerStatementFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The names of the company's customers among the ids, by name.</summary>
    Task<IReadOnlyList<string>> FindCustomerNamesAsync(
        IReadOnlyList<long> customerIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Customer statement report (SD-UC-038) and its statements (SD-UC-039): per document currency and customer the balance on the
/// period end, or per customer and currency the opening balance, the period's lines and the closing balance, with a total per
/// currency and in the base currency (SD-BR-801, SD-BR-807, SD-BR-821). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class CustomerStatementService(
    ICustomerStatementRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The customers per currency with a balance, at most Rows customers.</summary>
    public async Task<CustomerStatementReportDto> SummaryAsync(CustomerStatementQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = PeriodOf(query);
        var (documents, clearings, baseCurrency, rounder) = await ReadAsync(FilterOf(query, to, detail: false), cancellationToken);
        var result = CustomerStatementReport.Summarize(
            documents, clearings, to, CustomerStatementReport.RowsOf(query.Rows), baseCurrency, rounder);
        return new(from, to, baseCurrency,
            [.. result.Rows.Select(r => new CustomerStatementRowDto(r.CustomerId, r.CustomerName, r.CurrencyCode, r.BalAmt))],
            Totals(result.CurrencyTotals), Dto(result.BaseTotal));
    }

    /// <summary>The statements of the picked customers, or of every customer of the conditions.</summary>
    public async Task<CustomerStatementDetailDto> DetailAsync(CustomerStatementQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = PeriodOf(query);
        var (documents, clearings, baseCurrency, rounder) = await ReadAsync(FilterOf(query, to, detail: true), cancellationToken);
        var result = CustomerStatementReport.Statements(documents, clearings, from, to, baseCurrency, rounder);
        return new(from, to, baseCurrency,
            [
                .. result.Statements.Select(s => new CustomerStatementDto(
                    s.CustomerId, s.CustomerName, s.CurrencyCode, Dto(s.Amounts),
                    new(s.Aging.CurAmt, s.Aging.OneAmt, s.Aging.TwoAmt, s.Aging.ThreeAmt, s.Aging.FourAmt),
                    [
                        .. s.Lines.Select(l => new CustomerStatementLineDto(
                            l.LineType, l.LineDt, l.TypeNo, l.DnNo, l.DueDt, l.InvAmt, l.AmtDue, l.RcptAmt, l.DcAmt, l.CreditAmt, l.PayAmt,
                            l.BalAmt, l.PayMethod, l.RefNo)),
                    ])),
            ],
            Totals(result.CurrencyTotals), Dto(result.BaseTotal));
    }

    /// <summary>The period of the query: ToDt today in the company time zone by default, FromDt 120 days before it.</summary>
    public (DateOnly From, DateOnly To) PeriodOf(CustomerStatementQuery query) =>
        CustomerStatementReport.Period(query.FromDt, query.ToDt, clock.Today());

    /// <summary>The customer name start as searched: trimmed and in upper case, null when empty.</summary>
    public static string? NameOf(CustomerStatementQuery query) =>
        string.IsNullOrWhiteSpace(query.CName) ? null : query.CName.Trim().ToUpperInvariant();

    /// <summary>The currency as searched: trimmed and in upper case, null for every currency.</summary>
    public static string? CurrencyOf(CustomerStatementQuery query) =>
        string.IsNullOrWhiteSpace(query.CurrencyCode) ? null : query.CurrencyCode.Trim().ToUpperInvariant();

    /// <summary>The statements' customers, distinct; null when none are given.</summary>
    public static IReadOnlyList<long>? CustomersOf(CustomerStatementQuery query) =>
        query.CustomerIds is { Length: > 0 } ids ? [.. ids.Distinct()] : null;

    private static CustomerStatementFilter FilterOf(CustomerStatementQuery query, DateOnly to, bool detail) =>
        new(to, NameOf(query), CurrencyOf(query), detail ? CustomersOf(query) : null);

    private static CustomerStatementAmountsDto Dto(CustomerStatementAmounts a) =>
        new(a.OpeningAmt, a.InvAmt, a.RcptAmt, a.DcAmt, a.CreditAmt, a.PayAmt, a.ClosingAmt);

    private static List<CustomerStatementCurrencyTotalDto> Totals(IEnumerable<CustomerStatementCurrencyTotal> totals) =>
        [.. totals.Select(t => new CustomerStatementCurrencyTotalDto(t.CurrencyCode, Dto(t.Amounts)))];

    private async Task<(IReadOnlyList<ArAgingDocument>, IReadOnlyList<CustomerStatementClearing>, string, IAmountRounder)> ReadAsync(
        CustomerStatementFilter filter, CancellationToken cancellationToken)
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
