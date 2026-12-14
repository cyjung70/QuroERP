namespace QuroErp.Domain.Common.Auth;

/// <summary>
/// Screen paths that guard APIs (security.md "권한", app-shell.md 3.2): an API answers a caller whose role has a menu in use
/// with this <c>program_id</c>. Each path here has a screen menu and an admin Full Access row in the seed.
/// </summary>
public static class ScreenPaths
{
    public const string Item = "/bc/item";
    public const string Code = "/bc/code";
    public const string CodeMajor = "/bc/code-major";
    public const string ItemBarcode = "/bc/item-barcode";
    public const string PurchasePrice = "/bc/purchase-price";
    public const string PurchaseOrder = "/mm/purchase-order";
    public const string PurchaseSimulation = "/mm/purchase-simulation";
    public const string PurchaseRequest = "/mm/purchase-request";
    public const string GoodsReceipt = "/mm/goods-receipt";
    public const string SupplierInvoice = "/mm/supplier-invoice";
    public const string ApPayment = "/mm/ap-payment";
    public const string ArReceipt = "/sd/ar-receipt";
    public const string Company = "/bc/company";
    public const string Currency = "/bc/currency";
    public const string User = "/bc/user";
    public const string CompanyMenu = "/bc/company-menu";
    public const string RoleMenu = "/bc/role-menu";
    public const string ExchangeRate = "/bc/exchange-rate";
    public const string TaxCode = "/bc/tax-code";
    public const string TaxArea = "/bc/tax-area";
    public const string LocalizationSetting = "/bc/localization-setting";
    public const string SetItem = "/bc/set-item";
    public const string SetItemDownload = "/bc/set-item-download";
    public const string SalesPrice = "/bc/sales-price";
    public const string AlternateItem = "/bc/alternate-item";
    public const string AlternateItemGroup = "/bc/alternate-item-group";
    public const string ChangeCustomerName = "/bc/change-customer-name";
    public const string Cart = "/bc/cart";
    public const string CartDetail = "/bc/cart-detail";
    public const string Vendor = "/mm/vendor";
    public const string Warehouse = "/mm/warehouse";
    public const string Location = "/mm/location";
    public const string Pallet = "/mm/pallet";
    public const string LabelFormat = "/mm/label-format";
    public const string LabelPrint = "/mm/label-print";
    public const string LotTrace = "/mm/lot-trace";
    public const string Customer = "/sd/customer";
    public const string SalesOrder = "/sd/sales-order";
    public const string SalesOrderClosing = "/sd/sales-order-closing";
    public const string ItemCatalog = "/sd/item-catalog";
    public const string Shipment = "/sd/shipment";
    public const string SalesInvoice = "/sd/sales-invoice";
    public const string CreditMemo = "/sd/credit-memo";
    public const string CreditMemoApply = "/sd/credit-memo-apply";
    public const string CreditMemoApplyReceipt = "/sd/credit-memo-apply-receipt";
    public const string Assembly = "/sd/assembly";
    public const string StockTransfer = "/mm/stock-transfer";
    public const string UnplannedReceipt = "/mm/unplanned-receipt";
    public const string StockCount = "/mm/stock-count";
    public const string VendorReturn = "/mm/vendor-return";
    public const string SalesReturn = "/sd/sales-return";
    public const string InventoryStatementReport = "/mm/report-inventory-statement";
    public const string StockReconciliation = "/mm/stock-reconciliation";
    public const string InventoryClosing = "/mm/inventory-closing";

    /// <summary>The closing cancel has its own menu, so roles get closing and cancel apart (MM-BR-415).</summary>
    public const string InventoryClosingCancel = "/mm/inventory-closing-cancel";
    public const string OpenSalesOrderReport = "/sd/report-open-sales-order";
    public const string ArAgingReport = "/sd/report-ar-aging";
    public const string OpenBalanceReport = "/sd/report-open-balance";
    public const string MonthlyReport = "/sd/report-monthly";
    public const string DailyReport = "/sd/report-daily";
    public const string CustomerTransactionReport = "/sd/report-customer-transactions";
    public const string CustomerStatementReport = "/sd/report-customer-statement";
    public const string CustomerBalanceReport = "/sd/report-customer-balance";
    public const string ArStatusReport = "/sd/report-ar-status";
    public const string PeriodSalesReport = "/sd/report-period-sales-by-class";
    public const string LostSalesOrderReport = "/sd/report-lost-sales-order";
    public const string ApStatusReport = "/mm/report-ap-status";
    public const string ItemTransactionReport = "/mm/report-item-transactions";
    public const string VendorCenterReport = "/mm/report-vendor-center";
    public const string VendorTransactionReport = "/mm/report-vendor-transactions";
    public const string VatPurchaseReport = "/mm/report-vat-purchase";
    public const string CustomerPaymentReport = "/sd/report-customer-payment";
    public const string MonthlyAverageSalesReport = "/sd/report-monthly-average-sales";
    public const string SalesAnalysisReport = "/sd/report-sales-by-customer";
    public const string CreditMemoReasonReport = "/sd/report-credit-memo-reason";
    public const string CustomerListReport = "/sd/report-customer-list";
    public const string CustomerCenterReport = "/sd/report-customer-center";
    public const string Quotation = "/sd/quotation";
    public const string SalesTaxReport = "/sd/report-sales-tax";
    public const string VatSalesReport = "/sd/report-vat-sales";
    public const string VendorBalanceReport = "/mm/report-vendor-balance";
    public const string ApAgingReport = "/mm/report-ap-aging";
    public const string BackOrderList = "/mm/back-order-list";
    public const string InventoryAgingReport = "/mm/report-inventory-aging";
    public const string ItemListReport = "/mm/report-item-list";

    /// <summary>Every path above. A test checks the seed gives the admin role Full Access to each.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Item, Code, CodeMajor, ItemBarcode, PurchasePrice, PurchaseOrder, PurchaseRequest, GoodsReceipt, Company, Currency, User, CompanyMenu, RoleMenu,
        ExchangeRate, TaxCode, TaxArea, LocalizationSetting, SetItem, SalesPrice, AlternateItem, AlternateItemGroup, Vendor,
        Warehouse, Customer, SalesOrder, Shipment, SupplierInvoice, SalesInvoice, Location, Pallet, LabelFormat, LabelPrint,
        Assembly, LotTrace, StockTransfer, ApPayment, InventoryStatementReport, ArReceipt, CreditMemo, CreditMemoApply,
        CreditMemoApplyReceipt, OpenSalesOrderReport, ArAgingReport, ApStatusReport, StockCount, UnplannedReceipt,
        ItemTransactionReport, VendorCenterReport, VendorTransactionReport, VatPurchaseReport, VendorReturn, SalesOrderClosing, ItemCatalog,
        ItemTransactionReport, VendorCenterReport, VendorTransactionReport, VatPurchaseReport, VendorReturn, SalesOrderClosing,
        OpenBalanceReport,
        MonthlyReport,
        DailyReport,
        CustomerTransactionReport,
        CustomerStatementReport,
        CustomerPaymentReport,
        CustomerBalanceReport,
        ArStatusReport,
        MonthlyAverageSalesReport,
        PeriodSalesReport,
        SalesAnalysisReport,
        CreditMemoReasonReport,
        LostSalesOrderReport,
        CustomerListReport,
        CustomerCenterReport,
        Quotation,
        SalesTaxReport,
        VatSalesReport,
        SalesReturn,
        StockReconciliation,
        ChangeCustomerName,
        Cart,
        CartDetail,
        SetItemDownload,
        VendorBalanceReport,
        ApAgingReport,
        InventoryClosing,
        InventoryClosingCancel,
        PurchaseSimulation,
        BackOrderList,
        InventoryAgingReport,
        ItemListReport,
    ];
}
