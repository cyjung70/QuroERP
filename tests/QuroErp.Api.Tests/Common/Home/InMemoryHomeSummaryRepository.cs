using System.Data;
using QuroErp.Application.Common.Home;
using QuroErp.Domain.Common.Home;

namespace QuroErp.Api.Tests.Common.Home;

/// <summary>Fixed home summary reads; the period passed to the sales order sum is kept for the tests.</summary>
public sealed class InMemoryHomeSummaryRepository : IHomeSummaryRepository
{
    public (DateOnly From, DateOnly To)? LastPeriod { get; private set; }

    public Task<decimal> SumSalesOrderBaseAmtAsync(
        DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastPeriod = (fromDt, toDt);
        return Task.FromResult(1_250_000.4m);
    }

    public Task<HomeOpenSalesOrderCounts> CountOpenSalesOrdersAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(new HomeOpenSalesOrderCounts(12, 3));

    public Task<int> CountNegativeStockAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(2);

    public Task<IReadOnlyList<HomeOpenInvoice>> FindOpenSupplierInvoicesAsync(
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<HomeOpenInvoice>>([new(500_000m, 500_000m, 200_000m), new(100m, 135_050m, 100m)]);

    public Task<int> CountDraftPurchaseOrdersAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(1);

    public Task<int> CountPurchaseOrdersToReceiveAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(4);

    public Task<int> CountReceiptsToInvoiceAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(0);

    public Task<int> CountShipmentsToBillAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(7);

    public Task<int> CountSalesInvoicesToCollectAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(120);

    public Task<HomeDraftDocumentCounts> CountDraftDocumentsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(new HomeDraftDocumentCounts(12, 3, 7, 2));
}
