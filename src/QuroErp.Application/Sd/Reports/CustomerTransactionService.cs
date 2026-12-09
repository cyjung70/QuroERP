using System.Data;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>The documents of the customer transaction report: one customer's, dated From to To, both days included.</summary>
public sealed record CustomerTransactionFilter(long CustomerId, DateOnly From, DateOnly To);

/// <summary>Reads of the customer transaction report (SD-UC-040). Every read is the signed-in company's.</summary>
public interface ICustomerTransactionRepository
{
    /// <summary>The customer's name, or null when the company has no such customer.</summary>
    Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The customer's sales orders, invoices (void ones too), Credit Memos and receipts of the period (SD-BR-808), in no order.
    /// </summary>
    Task<IReadOnlyList<CustomerTransaction>> FindAsync(
        CustomerTransactionFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Customer transaction report (SD-UC-040): one customer's sales orders, invoices, Credit Memos and receipts of a period by date
/// (SD-BR-808). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class CustomerTransactionService(
    ICustomerTransactionRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext, IBusinessClock clock)
{
    /// <summary>The code of a missing condition.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>The not found code of a customer the company does not have.</summary>
    public const string NotFoundCode = "Common-E-006";

    /// <summary>The documents of the query's customer and period.</summary>
    /// <exception cref="BadRequestException">Common-E-005 (customerId) without a customer.</exception>
    /// <exception cref="NotFoundException">Common-E-006 when the company has no such customer.</exception>
    public async Task<CustomerTransactionReportDto> ReportAsync(CustomerTransactionQuery query, CancellationToken cancellationToken)
    {
        var customerId = query.CustomerId ?? throw new BadRequestException(RequiredCode, "customerId");
        var (from, to) = PeriodOf(query);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var name = await repository.FindCustomerNameAsync(customerId, companyId, tx, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, customerId);
        var documents = await repository.FindAsync(new CustomerTransactionFilter(customerId, from, to), companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return new CustomerTransactionReportDto(customerId, name, from, to,
        [
            .. CustomerTransactionReport.Order(documents).Select(d => new CustomerTransactionRowDto(
                d.TransType, d.DocumentId, d.TransNo, d.TransDt, d.CurrencyCode, d.SoAmt, d.InvoiceAmt, d.PaymentAmt, d.BalAmt,
                d.ApplyCreditAmt, d.DcAmt)),
        ]);
    }

    /// <summary>The period of the query: the last 120 days up to today in the company time zone by default.</summary>
    public (DateOnly From, DateOnly To) PeriodOf(CustomerTransactionQuery query) =>
        CustomerTransactionReport.Period(query.From, query.To, clock.Today());
}
