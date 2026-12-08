using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Codes;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.FieldPolicies;
using QuroErp.Application.Bc.Items;
using QuroErp.Application.Common;
using QuroErp.Application.Bc.PurchasePrices;
using QuroErp.Application.Bc.SetItems;
using QuroErp.Application.Bc.SalesPrices;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Bc.Menus;
using QuroErp.Application.Bc.Roles;
using QuroErp.Application.Bc.UserProfiles;
using QuroErp.Application.Bc.Users;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.I18n;
using QuroErp.Application.Mm.ApPayments;
using QuroErp.Application.Sd.ArReceipts;
using QuroErp.Application.Sd.CreditApplications;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.Labels;
using QuroErp.Application.Mm.Locations;
using QuroErp.Application.Mm.Lots;
using QuroErp.Application.Mm.Pallets;
using QuroErp.Application.Mm.GoodsReceipts;
using QuroErp.Application.Mm.SupplierInvoices;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Mm.Vendors;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Application.Mm.StockCounts;
using QuroErp.Application.Mm.StockTransfers;
using QuroErp.Application.Sd.CreditMemos;
using QuroErp.Application.Sd.SalesInvoices;
using QuroErp.Application.Sd.Assemblies;
using QuroErp.Application.Sd.Shipments;
using QuroErp.Application.Sd.Reports;
using QuroErp.Application.Mm.Reports;

namespace QuroErp.Application;

public static class DependencyInjection
{
    /// <summary>Application 서비스를 등록한다. TimeProvider와 Repository 구현은 호스트·Infrastructure가 등록한다.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Time zones of every company are cached once for the host; the clock of a request uses the request's company
        services.AddSingleton(CompanyTimeZones.Create);
        services.AddScoped<IBusinessClock>(provider => new BusinessClock(
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<CompanyTimeZones>(),
            provider.GetRequiredService<ICompanyContext>()));
        // posting-events.md: the Community defaults. A handler or publisher registered after AddApplication replaces them
        services.AddScoped<IPostingEventPublisher, OutboxPostingEventPublisher>();
        services.AddSingleton<IPostingHandler, NoOpPostingHandler>();
        services.AddScoped<LoginService>();
        services.AddScoped<ApiKeyAuthenticator>();
        services.AddScoped<TranslationService>();
        services.AddScoped<ICodeValidator, CodeValidator>();
        services.AddScoped<CodeService>();
        services.AddScoped<CodeMajorService>();
        services.AddScoped<CodeMinorService>();
        services.AddScoped<PurchasePriceService>();
        services.AddScoped<SetItemService>();
        services.AddScoped<SalesPriceService>();
        services.AddScoped<CompanyLogoService>();
        services.AddScoped<CompanyService>();
        services.AddScoped<CompanyBasicDataService>();
        services.AddScoped<BusinessPlaceService>();
        services.AddScoped<FieldPolicyService>();
        services.AddScoped<AuthSettingService>();
        services.AddScoped<SystemAdminGuard>();
        services.AddScoped<LocalizationService>();
        services.AddScoped<LocalizationSettingService>();
        services.AddScoped<CurrencyService>();
        services.AddScoped<ExchangeRateService>();
        services.AddScoped<TaxCodeService>();
        services.AddScoped<ITaxRateProvider, TaxAreaRateProvider>();
        services.AddScoped<TaxAreaService>();
        services.AddScoped<InventorySettingService>();
        services.AddScoped<ItemService>();
        services.AddScoped<ItemImageService>();
        services.AddScoped<ItemBarcodeService>();
        services.AddScoped<AlternateItemService>();
        services.AddScoped<AlternateItemGroupService>();
        services.AddScoped<WarehouseService>();
        services.AddScoped<LocationService>();
        services.AddScoped<PalletService>();
        services.AddScoped<VendorService>();
        services.AddScoped<CustomerService>();
        services.AddScoped<SalesOrderService>();
        services.AddScoped<SalesOrderPrintService>();
        services.AddScoped<AssemblyService>();
        services.AddScoped<StockTransferService>();
        services.AddScoped<StockCountService>();
        services.AddScoped<ShipmentService>();
        services.AddScoped<ShipmentPrintService>();
        services.AddScoped<SalesInvoiceService>();
        services.AddScoped<SalesInvoicePrintService>();
        services.AddScoped<CreditMemoService>();
        services.AddScoped<CreditMemoPrintService>();
        services.AddScoped<PurchaseOrderService>();
        services.AddScoped<GoodsReceiptService>();
        services.AddScoped<GoodsReceiptLabelService>();
        services.AddScoped<SupplierInvoiceService>();
        services.AddScoped<ApPaymentService>();
        services.AddScoped<ArReceiptService>();
        services.AddScoped<CreditApplicationService>();
        services.AddScoped<PurchaseOrderPrintService>();
        services.AddScoped<RoleService>();
        services.AddScoped<MenuService>();
        services.AddSingleton<MenuPermissionService>();
        services.AddScoped<UserProfileService>();
        services.AddScoped<UserService>();
        services.AddScoped<DocumentNumberService>();
        services.AddScoped<InventoryService>();
        services.AddScoped<LotService>();
        services.AddScoped<LotTraceService>();
        services.AddScoped<LotTracePrintService>();
        services.AddScoped<InventoryStatementService>();
        services.AddScoped<InventoryStatementPrintService>();
        services.AddScoped<VatPurchaseService>();
        services.AddScoped<VatPurchasePrintService>();
        services.AddScoped<OpenSalesOrderService>();
        services.AddScoped<OpenSalesOrderPrintService>();
        services.AddScoped<ArAgingService>();
        services.AddScoped<ArAgingPrintService>();
        services.AddScoped<LabelPrintService>();
        services.AddScoped<LabelFormatService>();
        services.AddScoped<LabelPrintRequestService>();
        services.AddScoped<LabelScanService>();
        return services;
    }
}
