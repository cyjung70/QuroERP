using System.Data;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>Reads of the daily report (SD-UC-042). Every read is the signed-in company's.</summary>
public interface IDailyReportRepository
{
    /// <summary>
    /// The documents dated on the day (SD-BR-810): invoices and Credit Memos (not void), goods receipts (not void), payments and
    /// receipts, each with its partner and total.
    /// </summary>
    Task<IReadOnlyList<DailyTransaction>> FindAsync(DateOnly day, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Daily report (SD-UC-042): the day's invoices, Credit Memos, goods receipts, payments and receipts (SD-BR-810), and for the printed
/// report the sales per customer and the receipts. Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class DailyReportService(
    IDailyReportRepository repository,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    public async Task<DailyReportDto> ReportAsync(DailyReportQuery query, CancellationToken cancellationToken)
    {
        var day = DayOf(query);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transactions = await repository.FindAsync(day, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return new(day,
            [.. DailyReport.Rows(transactions).Select(Dto)],
            [.. DailyReport.SalesByCustomer(transactions).Select(s =>
                new DailyReportSalesDto(s.CustomerId, s.CustomerName, s.CurrencyCode, s.InvoiceAmt, s.CreditMemoAmt, s.SalesAmt))],
            [.. DailyReport.Receipts(transactions).Select(Dto)]);
    }

    /// <summary>The document date of the query, today in the company time zone without it (SD-BR-810).</summary>
    public DateOnly DayOf(DailyReportQuery query) => query.CurDt ?? clock.Today();

    private static DailyReportRowDto Dto(DailyTransaction t) =>
        new(t.TransType, t.DocumentId, t.TransNo, t.PartnerId, t.PartnerName, t.CurrencyCode, t.Amount);
}
