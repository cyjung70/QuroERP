using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Carts;
using QuroErp.Web.Bc.Codes;
using QuroErp.Web.Bc.Companies;
using QuroErp.Web.Bc.CustomerNames;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.Menus;
using QuroErp.Web.Bc.PurchasePrices;
using QuroErp.Web.Bc.Roles;
using QuroErp.Web.Bc.SalesPrices;
using QuroErp.Web.Bc.SetItems;
using QuroErp.Web.Bc.Tax;
using QuroErp.Web.Bc.UserProfiles;
using QuroErp.Web.Bc.Users;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.ApPayments;
using QuroErp.Web.Sd.Catalog;
using QuroErp.Web.Mm.GoodsReceipts;
using QuroErp.Web.Mm.Inventory;
using QuroErp.Web.Mm.Labels;
using QuroErp.Web.Mm.Locations;
using QuroErp.Web.Mm.Lots;
using QuroErp.Web.Mm.Reports;
using QuroErp.Web.Sd.Reports;
using QuroErp.Web.Mm.Pallets;
using QuroErp.Web.Mm.StockCounts;
using QuroErp.Web.Mm.StockTransfers;
using QuroErp.Web.Mm.SupplierInvoices;
using QuroErp.Web.Mm.UnplannedReceipts;
using QuroErp.Web.Mm.PurchaseOrders;
using QuroErp.Web.Mm.VendorReturns;
using QuroErp.Web.Mm.Vendors;
using QuroErp.Web.Sd.ArReceipts;
using QuroErp.Web.Sd.CreditApplications;
using QuroErp.Web.Sd.CreditMemos;
using QuroErp.Web.Sd.Customers;
using QuroErp.Web.Sd.Quotations;
using QuroErp.Web.Sd.SalesInvoices;
using QuroErp.Web.Sd.SalesOrders;
using QuroErp.Web.Sd.SalesReturns;
using QuroErp.Web.Sd.Assemblies;
using QuroErp.Web.Sd.Shipments;
using QuroErp.Web.Mm.Warehouses;

namespace QuroErp.Web.Common;

/// <summary>Typed clients for business APIs. They send the signed-in user's token (AccessTokenProvider).</summary>
public static class WebApiClients
{
    public static IServiceCollection AddWebApiClients(this IServiceCollection services, IConfiguration configuration)
    {
        var apiBaseUrl = new Uri(configuration[WebAuthentication.ApiBaseUrlKey]
            ?? throw new InvalidOperationException($"Setting {WebAuthentication.ApiBaseUrlKey} is missing."));

        services.AddHttpClient<CompanyApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<BusinessPlaceApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<AuthSettingApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<InventorySettingApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CodeApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<LocalizationApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ItemApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ItemBarcodeApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ItemUploadApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<AlternateItemGroupApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CartApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<SetItemApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<AlternateItemApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<AlternateItemListApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<SalesPriceApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<WarehouseApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<LocationApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<PalletApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<LabelFormatApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<LabelPrintApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<LabelScanApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<UserProfileApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<UserApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<RoleApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<MenuApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CodeMinorApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CodeMajorApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CurrencyApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<TaxCodeApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<TaxAreaApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<VendorApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CustomerApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CustomerUploadApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CustomerNameChangeApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<SalesOrderApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<SalesOrderClosingApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<QuotationApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ShipmentApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<AssemblyApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<LotTraceApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<InventoryStatementApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ItemTransactionApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<VendorCenterApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<VatPurchaseApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<StockReconciliationApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<InventoryAgingApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ItemListApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<OpenSalesOrderApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<MonthlyAverageSalesApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<SalesAnalysisApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CreditMemoReasonApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<LostSalesOrderApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ArAgingApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<OpenBalanceApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CustomerListApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<SalesTaxApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<VatSalesApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CustomerCenterApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<MonthlyReportApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<DailyReportApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ItemCatalogApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CustomerTransactionApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CustomerStatementApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CustomerBalanceApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ArStatusApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<PeriodSalesApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ApStatusApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CustomerPaymentApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<BackOrderListApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<VendorTransactionApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<VendorBalanceApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<HomeSummaryApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ApAgingApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<SalesInvoiceApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CreditMemoApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<SalesReturnApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<LotApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<PurchaseOrderApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<GoodsReceiptApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<StockCountApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<UnplannedReceiptApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<StockTransferApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<LotApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<SupplierInvoiceApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<VendorReturnApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ApPaymentApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ArReceiptApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<CreditApplicationApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<PurchasePriceApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ExchangeRateApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<FieldPolicyApiClient>(http => http.BaseAddress = apiBaseUrl);
        services.AddHttpClient<ScreenAccessApiClient>(http => http.BaseAddress = apiBaseUrl);
        // Code lists for combo boxes, read once per circuit
        services.AddScoped<CodeDataSets>();
        // Field policies of a screen, read once per circuit (field-policy.md 3)
        services.AddScoped<FieldPolicyCache>();
        // Company time zone for every shown time (BC-BR-318)
        services.AddScoped(CompanyTime.Create);
        services.AddScoped<CompanyDateFormat>();
        // Write access of the screens, read once per screen path per circuit (security.md "화면 쓰기 권한")
        services.AddScoped<IScreenAccess, ScreenAccess>();
        return services;
    }
}
