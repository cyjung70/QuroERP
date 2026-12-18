using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.CreditApplications;
using QuroErp.Domain.Sd.CreditMemos;
using QuroErp.Domain.Sd.SalesInvoices;

namespace QuroErp.Application.Sd.CreditApplications;

/// <summary>
/// Credit Memo applications to a sales invoice (SD-UC-030, SD-UC-031). One save is one transaction: the lines, both documents'
/// balance and status (SD-BR-253) and the header total and date, or the header goes with its last line (SD-BR-256, SD-BR-257). A
/// save locks the invoice first and then the Credit Memos in id order, so two applications of one Credit Memo wait for each other
/// and never use more than its credit.
/// </summary>
public sealed class CreditApplicationService(
    ICreditApplicationRepository applications,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IPostingEventPublisher posting)
{
    /// <summary>The sales invoice does not exist. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    /// <summary>
    /// SD-BR-259: the invoice's amounts, the Credit Memos it can take credit from and this path's lines, with the customer's
    /// available credit (SD-BR-118).
    /// </summary>
    /// <exception cref="DomainException">Common-E-005 for an applyFlag other than I or C.</exception>
    /// <exception cref="NotFoundException">Common-E-006 for an id that is not a sales invoice of the company.</exception>
    public async Task<CreditApplicationDto> GetAsync(long salesInvoiceId, string? applyFlag, CancellationToken cancellationToken)
    {
        var flag = CreditApplicationRules.Flag(applyFlag);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(salesInvoiceId, flag, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// SD-BR-260: the applications of the receipt lines' invoices by both paths (I and C), for the receipt window's history grid.
    /// Ids of other companies or unknown ids give no rows.
    /// </summary>
    /// <exception cref="DomainException">Common-E-005 for no id, an id that is not a number above 0, or more than 200 ids.</exception>
    public async Task<IReadOnlyList<CreditApplicationHistoryDto>> HistoryAsync(string? salesInvoiceIds, CancellationToken cancellationToken)
    {
        var ids = CreditApplicationRules.HistoryIds(salesInvoiceIds);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await applications.FindHistoryAsync(ids, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return rows;
    }

    /// <summary>
    /// Adds the new lines and deletes the saved lines left out, giving their amount back to both documents (SD-BR-253, SD-BR-255).
    /// </summary>
    /// <exception cref="DomainException">SD-E-251, 252, 254, 255, 262; Common-E-005; Common-E-006 for a Credit Memo; BC-E-412.</exception>
    /// <exception cref="ConcurrencyException">updatedAt is missing or differs from the invoice's.</exception>
    /// <exception cref="NotFoundException">Common-E-006 for an id that is not a sales invoice of the company.</exception>
    public async Task<CreditApplicationDto> SaveAsync(
        long salesInvoiceId, string? applyFlag, SaveCreditApplicationRequest request, string user, CancellationToken cancellationToken)
    {
        var flag = CreditApplicationRules.Flag(applyFlag);
        if (request.Lines is null)
        {
            throw new DomainException(CreditApplicationRules.RequiredCode, "lines");
        }
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var invoice = await FindInvoiceAsync(salesInvoiceId, forUpdate: true, transaction, cancellationToken);
        if (request.UpdatedAt is not { } updatedAt || invoice.UpdatedAt != updatedAt)
        {
            throw new ConcurrencyException();
        }
        var header = await applications.FindHeaderAsync(salesInvoiceId, flag, companyId, transaction, cancellationToken);
        var stored = header is null ? [] : await applications.FindLinesAsync(header.Id, companyId, transaction, cancellationToken);
        var creditMemoIds = stored.Select(l => l.CreditMemoId).Concat(request.Lines.Where(l => l.Id is null).Select(l => l.CreditMemoId))
            .Where(id => id != salesInvoiceId).Distinct().ToList();
        var creditMemos = (await applications.LockDocumentsAsync(creditMemoIds, companyId, transaction, cancellationToken)).ToDictionary(d => d.Id);
        var (baseCurrency, rounder) = await AmountsAsync(transaction, cancellationToken);

        var calculation = CreditApplicationRules.Calculate(
            invoice.ToDocument(), request.ClsDt, [.. stored.Select(l => l.ToStored())],
            [.. request.Lines.Select(l => new CmClearInput(l.Id, l.CreditMemoId, l.ClsAmt))], creditMemos, baseCurrency, rounder);

        var changed = calculation.Added.Count > 0 || calculation.DeletedLineIds.Count > 0;
        var before = changed ? await ReadAsync(salesInvoiceId, flag, transaction, cancellationToken) : null;
        if (changed)
        {
            var headerId = header?.Id
                ?? await applications.InsertHeaderAsync(
                    salesInvoiceId, flag, calculation.TotalAmt, calculation.ClsDt!.Value, user, companyId, transaction, cancellationToken);
            await applications.WriteLinesAsync(
                headerId, calculation.Added, calculation.DeletedLineIds, user, companyId, transaction, cancellationToken);
            if (calculation.ClsDt is not { } clsDt)
            {
                await applications.DeleteHeaderAsync(headerId, companyId, transaction, cancellationToken);
            }
            else if (header is not null)
            {
                await applications.UpdateHeaderAsync(headerId, calculation.TotalAmt, clsDt, user, companyId, transaction, cancellationToken);
            }
            await applications.UpdateDocumentsAsync(calculation.Documents, user, companyId, transaction, cancellationToken);
        }
        var dto = await ReadAsync(salesInvoiceId, flag, transaction, cancellationToken);
        if (before is not null)
        {
            // posting-events.md: the application as it was is reversed, then the application as saved is posted
            await posting.PublishAllAsync(
                [
                    CreditApplicationPosting.Event(PostingEventTypes.ClearingReversed, before, invoice.ExchangeRate),
                    CreditApplicationPosting.Event(PostingEventTypes.ClearingPosted, dto, invoice.ExchangeRate),
                ], user, transaction, cancellationToken);
        }
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    private async Task<ApplyInvoiceRow> FindInvoiceAsync(long id, bool forUpdate, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var invoice = await applications.FindInvoiceAsync(id, forUpdate, companyContext.CompanyId, transaction, cancellationToken);
        // A Credit Memo is a sales invoice row too, but credit is applied to invoices only
        return invoice is { Type: SalesInvoiceTypes.Invoice } ? invoice : throw new NotFoundException(NotFoundCode, id);
    }

    private async Task<CreditApplicationDto> ReadAsync(long id, string flag, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var i = await FindInvoiceAsync(id, forUpdate: false, transaction, cancellationToken);
        var header = await applications.FindHeaderAsync(id, flag, companyId, transaction, cancellationToken);
        var lines = header is null ? [] : await applications.FindLinesAsync(header.Id, companyId, transaction, cancellationToken);
        var creditMemos = await applications.FindCreditMemosAsync(i.CustomerId, i.CurrencyCode, companyId, transaction, cancellationToken);
        var availableCredit = await applications.FindAvailableCreditAsync(i.CustomerId, companyId, transaction, cancellationToken);
        return new CreditApplicationDto(
            i.Id, i.DnNo, SalesInvoiceStatus.Of(i.Status == SalesInvoiceStatus.Void, i.TotDnAmt, i.BalAmt), i.CustomerId, i.CustomerName,
            i.CurrencyCode, flag, i.TotDnAmt, i.PaidAmt, i.AppliedAmt, header?.TotalAmt ?? 0m, i.BalAmt, header?.ClsDt, creditMemos,
            [.. lines.Select(l => new CreditApplicationLineDto(
                l.Id, l.CreditMemoId, l.CmNo, l.CmDt, l.ClsDt, CreditMemoRules.Flip(l.TotDnAmt), l.CreditAmt, l.ClsAmt, l.CreditAmt - l.ClsAmt,
                l.FxDiffBaseAmt))],
            i.UpdatedAt, availableCredit);
    }

    // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
    private async Task<(string BaseCurrency, IAmountRounder Rounder)> AmountsAsync(IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(transaction, cancellationToken);
        return (company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode,
            new AmountRounder(currencies.Where(c => c.UseYn).Select(c => new Currency(c.CurrencyCode, c.Decimals))));
    }
}
