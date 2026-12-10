using System.Data;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Application.Mm.Reports;

/// <summary>The documents of the vendor transaction report: one vendor's, dated From to To, both days included.</summary>
public sealed record VendorTransactionFilter(long VendorId, DateOnly From, DateOnly To);

/// <summary>Reads of the vendor transaction report (MM-UC-027). Every read is the signed-in company's.</summary>
public interface IVendorTransactionRepository
{
    /// <summary>The vendor's name, or null when the company has no such vendor.</summary>
    Task<string?> FindVendorNameAsync(long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The vendor's purchase orders (not cancelled), item goods receipts (not void), supplier invoices and Debit Memos (not void)
    /// and payments of the period (MM-BR-976), in no order.
    /// </summary>
    Task<IReadOnlyList<VendorTransaction>> FindAsync(
        VendorTransactionFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Vendor transaction report (MM-UC-027): one vendor's purchase orders, goods receipts, supplier invoices, vendor returns (Debit
/// Memos) and payments of a period, latest first (MM-BR-976). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class VendorTransactionService(
    IVendorTransactionRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext, IBusinessClock clock)
{
    /// <summary>The code of a missing condition.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>The not found code of a vendor the company does not have.</summary>
    public const string NotFoundCode = "Common-E-006";

    /// <summary>The documents of the query's vendor and period.</summary>
    /// <exception cref="BadRequestException">Common-E-005 (vendorId) without a vendor.</exception>
    /// <exception cref="NotFoundException">Common-E-006 when the company has no such vendor.</exception>
    public async Task<VendorTransactionReportDto> ReportAsync(VendorTransactionQuery query, CancellationToken cancellationToken)
    {
        var vendorId = query.VendorId ?? throw new BadRequestException(RequiredCode, "vendorId");
        var (from, to) = PeriodOf(query);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var name = await repository.FindVendorNameAsync(vendorId, companyId, tx, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, vendorId);
        var documents = await repository.FindAsync(new VendorTransactionFilter(vendorId, from, to), companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return new VendorTransactionReportDto(vendorId, name, from, to,
        [
            .. VendorTransactionReport.Order(documents).Select(d =>
                new VendorTransactionRowDto(d.TransType, d.DocumentId, d.TransNo, d.TransDt, d.Amount, d.CurrencyCode)),
        ]);
    }

    /// <summary>The period of the query: the last 120 days up to today in the company time zone by default (MM-BR-976).</summary>
    public (DateOnly From, DateOnly To) PeriodOf(VendorTransactionQuery query) =>
        VendorTransactionReport.Period(query.From, query.To, clock.Today());
}
