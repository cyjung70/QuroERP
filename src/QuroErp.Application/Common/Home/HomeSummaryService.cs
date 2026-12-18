using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Roles;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Common.Home;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Common.Home;

namespace QuroErp.Application.Common.Home;

/// <summary>Open sales orders by status: SO entered, RE shipping in progress.</summary>
public sealed record HomeOpenSalesOrderCounts(int So, int Re);

/// <summary>Reads of the home summary (app-shell.md 7.1, 7.2). Every read is the signed-in company's.</summary>
public interface IHomeSummaryRepository
{
    /// <summary>The sum of tot_base_amt of the sales orders with an order date from fromDt to toDt.</summary>
    Task<decimal> SumSalesOrderBaseAmtAsync(DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The sales orders with status SO and with status RE.</summary>
    Task<HomeOpenSalesOrderCounts> CountOpenSalesOrdersAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The item and warehouse pairs whose on-hand quantity over every location and lot is below zero.</summary>
    Task<int> CountNegativeStockAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The supplier invoices (type INV) with status OP or PA.</summary>
    Task<IReadOnlyList<HomeOpenInvoice>> FindOpenSupplierInvoicesAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The purchase orders with status DR.</summary>
    Task<int> CountDraftPurchaseOrdersAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The purchase orders with status PO or RE.</summary>
    Task<int> CountPurchaseOrdersToReceiveAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The goods receipts with a line whose received quantity less returned and invoiced quantity is above zero.</summary>
    Task<int> CountReceiptsToInvoiceAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The shipments with status OP or PB (not billed in full, not void).</summary>
    Task<int> CountShipmentsToBillAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The sales invoices (type IV) with status OP or PA.</summary>
    Task<int> CountSalesInvoicesToCollectAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The draft (confirm status DR) sales orders, shipments, goods receipts and supplier invoices (BC-BR-611).</summary>
    Task<HomeDraftDocumentCounts> CountDraftDocumentsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>Draft (confirm status DR) documents per document type.</summary>
public sealed record HomeDraftDocumentCounts(int SalesOrders, int Shipments, int GoodsReceipts, int SupplierInvoices);

/// <summary>
/// The home KPI cards, step counts and draft counts (app-shell.md 7.1, 7.2, 8.1). Computed on every request, no cache. Each value is read only
/// when the caller's role has the menu of its screen (BC-BR-214); otherwise it is null.
/// </summary>
public sealed class HomeSummaryService(
    IHomeSummaryRepository repository,
    ILocalizationRepository localization,
    MenuPermissionService permissions,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    // Every screen a value of the summary belongs to
    private static readonly string[] Screens =
    [
        ScreenPaths.SalesOrder, ScreenPaths.ItemListReport, ScreenPaths.SupplierInvoice, ScreenPaths.PurchaseOrder,
        ScreenPaths.GoodsReceipt, ScreenPaths.ApPayment, ScreenPaths.Shipment, ScreenPaths.SalesInvoice, ScreenPaths.ArReceipt,
    ];

    /// <param name="roleCode">The caller's role; without one every value is null.</param>
    public async Task<HomeSummaryDto> GetAsync(string? roleCode, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var (from, to) = HomeSummaryRules.Period(clock.Today());
        var granted = await GrantedAsync(companyId, roleCode, cancellationToken);
        bool Can(string path) => granted.Contains(path);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));

        decimal? salesOrderBaseAmt = Can(ScreenPaths.SalesOrder)
            ? HomeSummaryRules.BaseAmount(await repository.SumSalesOrderBaseAmtAsync(from, to, companyId, tx, cancellationToken), baseCurrency, rounder)
            : null;
        var openOrders = Can(ScreenPaths.SalesOrder) || Can(ScreenPaths.Shipment)
            ? await repository.CountOpenSalesOrdersAsync(companyId, tx, cancellationToken)
            : null;
        int? negativeStock = Can(ScreenPaths.ItemListReport) ? await repository.CountNegativeStockAsync(companyId, tx, cancellationToken) : null;
        var openInvoices = Can(ScreenPaths.SupplierInvoice) || Can(ScreenPaths.ApPayment)
            ? await repository.FindOpenSupplierInvoicesAsync(companyId, tx, cancellationToken)
            : null;

        var steps = new HomeStepCountsDto(
            Can(ScreenPaths.PurchaseOrder) ? await repository.CountDraftPurchaseOrdersAsync(companyId, tx, cancellationToken) : null,
            Can(ScreenPaths.GoodsReceipt) ? await repository.CountPurchaseOrdersToReceiveAsync(companyId, tx, cancellationToken) : null,
            Can(ScreenPaths.SupplierInvoice) ? await repository.CountReceiptsToInvoiceAsync(companyId, tx, cancellationToken) : null,
            Can(ScreenPaths.ApPayment) ? openInvoices!.Count : null,
            Can(ScreenPaths.Shipment) ? openOrders!.So + openOrders.Re : null,
            Can(ScreenPaths.SalesInvoice) ? await repository.CountShipmentsToBillAsync(companyId, tx, cancellationToken) : null,
            Can(ScreenPaths.ArReceipt) ? await repository.CountSalesInvoicesToCollectAsync(companyId, tx, cancellationToken) : null);

        // BC-BR-611: each draft count follows the menu of its document screen (the review grid has the same permission)
        var drafts = Can(ScreenPaths.SalesOrder) || Can(ScreenPaths.Shipment) || Can(ScreenPaths.GoodsReceipt) || Can(ScreenPaths.SupplierInvoice)
            ? await repository.CountDraftDocumentsAsync(companyId, tx, cancellationToken)
            : null;
        var pendingConfirm = new HomePendingConfirmDto(
            Can(ScreenPaths.SalesOrder) ? drafts!.SalesOrders : null,
            Can(ScreenPaths.Shipment) ? drafts!.Shipments : null,
            Can(ScreenPaths.GoodsReceipt) ? drafts!.GoodsReceipts : null,
            Can(ScreenPaths.SupplierInvoice) ? drafts!.SupplierInvoices : null);
        await uow.CommitAsync(cancellationToken);

        return new HomeSummaryDto(
            baseCurrency, from, to, salesOrderBaseAmt,
            Can(ScreenPaths.SalesOrder) ? new HomeOpenSalesOrdersDto(openOrders!.So, openOrders.Re) : null,
            negativeStock,
            Can(ScreenPaths.SupplierInvoice)
                ? new HomeApOpenInvoicesDto(openInvoices!.Count, HomeSummaryRules.OpenInvoiceBaseAmount(openInvoices, baseCurrency, rounder))
                : null,
            steps,
            pendingConfirm);
    }

    // The screens of the summary the role may read (read or Full Access), looked up before the summary's own transaction
    private async Task<HashSet<string>> GrantedAsync(long companyId, string? roleCode, CancellationToken cancellationToken)
    {
        var granted = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(roleCode))
        {
            return granted;
        }
        foreach (var path in Screens)
        {
            if (await permissions.GetAccessAsync(companyId, roleCode, path, cancellationToken) != MenuAccess.None)
            {
                granted.Add(path);
            }
        }
        return granted;
    }
}
