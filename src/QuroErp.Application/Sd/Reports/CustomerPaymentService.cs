using System.Data;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>
/// The receipts of the customer payment list: receipt date from From to To (both included) and the customer name starting with
/// CNamePrefix (upper case).
/// </summary>
public sealed record CustomerPaymentFilter(DateOnly From, DateOnly To, string? CNamePrefix);

/// <summary>Reads of the customer payment list (SD-UC-037). Every read is the signed-in company's.</summary>
public interface ICustomerPaymentRepository
{
    /// <summary>The AR receipts of the filter (SD-BR-806).</summary>
    Task<IReadOnlyList<CustomerPayment>> FindPaymentsAsync(
        CustomerPaymentFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Customer payment list (SD-UC-037): the AR receipts of the period by customer and receipt number, with a total per currency
/// (SD-BR-806). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class CustomerPaymentService(
    ICustomerPaymentRepository repository,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The receipts of the conditions.</summary>
    public async Task<CustomerPaymentReportDto> LinesAsync(CustomerPaymentQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = PeriodOf(query);
        var filter = new CustomerPaymentFilter(from, to, CustomerPaymentReport.NamePrefixOf(query.CName));

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var payments = await repository.FindPaymentsAsync(filter, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var result = CustomerPaymentReport.Lines(payments);
        return new(from, to,
            [.. result.Rows.Select(p => new CustomerPaymentRowDto(
                p.Id, p.CustomerId, p.CustomerName, p.ClsArNo, p.ClsDt, p.PayMethod, p.RefNo, p.Remarks, p.CurrencyCode, p.TotalAmt))],
            [.. result.CurrencyTotals.Select(t => new CustomerPaymentTotalDto(t.CurrencyCode, t.TotalAmt))]);
    }

    /// <summary>The receipt date period of the query: the given dates, this month by default (SD-BR-806).</summary>
    public (DateOnly From, DateOnly To) PeriodOf(CustomerPaymentQuery query) =>
        CustomerPaymentReport.Period(query.FromDt, query.ToDt, clock.Today());
}
