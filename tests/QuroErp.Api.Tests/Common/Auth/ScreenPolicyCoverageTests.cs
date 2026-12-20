using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using QuroErp.Api.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Common.Auth;

/// <summary>
/// Every API change goes through a screen path policy (security.md "권한", TASK-CORE-059): no role checks are left, and every
/// policy path is one the seed gives the admin role Full Access to (ScreenPaths.All, checked against the seed in the database tests).
/// </summary>
public class ScreenPolicyCoverageTests
{
    // Changes that are not screen data: sign-in, the caller's own password and profile
    private static readonly string[] OwnChanges =
    [
        "AuthController.Login", "AuthController.Refresh", "AuthController.Logout", "AuthController.ChangePassword",
        "AuthController.AutoLogin", "UserProfileController.Update", "UserProfileController.RevokeTokens",
        // The notice board checks no menu permission; the service lets only the author change or delete (notice-board.md 2,
        // BC-BR-651, BC-BR-653, BC-BR-655). Pin checks the company menu in the action, after the notice is found (BC-BR-654)
        "NoticeController.Create", "NoticeController.Update", "NoticeController.Pin", "NoticeController.Delete",
        "NoticeController.AddComment", "NoticeController.UpdateComment", "NoticeController.DeleteComment",
    ];

    private static IEnumerable<(Type Controller, MethodInfo Action)> Actions() =>
        typeof(ScreenPolicy).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any())
                .Select(m => (t, m)));

    private static IEnumerable<AuthorizeAttribute> AuthorizeOf(Type controller, MethodInfo action) =>
        controller.GetCustomAttributes<AuthorizeAttribute>().Concat(action.GetCustomAttributes<AuthorizeAttribute>());

    // The screen policy paths of the action, and the paths it picks from the request and checks itself (ScreenPathsChecked)
    private static IReadOnlyList<string> ScreenPathsOf(Type controller, MethodInfo action) =>
    [
        .. AuthorizeOf(controller, action).Select(a => a.Policy)
            .Where(p => p?.StartsWith(ScreenPolicy.Prefix, StringComparison.Ordinal) == true).Select(p => p![ScreenPolicy.Prefix.Length..]),
        .. action.GetCustomAttributes<ScreenPathsCheckedAttribute>().SelectMany(a => a.Paths),
    ];

    [Fact, Trait("Id", "BC-UT-214")]
    public void NoActionChecksARole()
    {
        Actions().Where(a => AuthorizeOf(a.Controller, a.Action).Any(x => !string.IsNullOrEmpty(x.Roles)))
            .Select(a => $"{a.Controller.Name}.{a.Action.Name}").Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public void EveryChange_HasAScreenPolicy_OnASeededPath()
    {
        var changes = Actions()
            .Where(a => a.Action.GetCustomAttributes<HttpMethodAttribute>().SelectMany(h => h.HttpMethods).Any(m => m is not ("GET" or "HEAD")))
            .Where(a => !OwnChanges.Contains($"{a.Controller.Name}.{a.Action.Name}"))
            .ToList();

        changes.Where(a => ScreenPathsOf(a.Controller, a.Action).Count == 0)
            .Select(a => $"{a.Controller.Name}.{a.Action.Name}").Should().BeEmpty();
        changes.SelectMany(a => ScreenPathsOf(a.Controller, a.Action)).Distinct().Should().BeSubsetOf(ScreenPaths.All);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public void ScreenOnlyReads_HaveTheirScreenPolicy()
    {
        var reads = Actions().Where(a => ScreenPathsOf(a.Controller, a.Action).Count > 0
                && a.Action.GetCustomAttributes<HttpMethodAttribute>().SelectMany(h => h.HttpMethods).Contains("GET"))
            .Select(a => $"{a.Controller.Name}.{a.Action.Name}");

        reads.Should().BeEquivalentTo(
            "UserController.Search", "UserController.Get", "UserController.Previous", "UserController.Next",
            "RoleController.GetMenus", "RoleController.GetUnassignedMenus",
            "PurchaseOrderController.Search", "PurchaseOrderController.Get",
            // TASK-MM-045: request import of the purchase order screen (MM-BR-554); requests are read on their own screen
            "PurchaseOrderController.OpenRequestLines", "PurchaseRequestController.Search", "PurchaseRequestController.Get",
            "GoodsReceiptController.Search", "GoodsReceiptController.Get", "GoodsReceiptController.OpenPoLines",
            "GoodsReceiptController.PalletLabels",
            "SupplierInvoiceController.Search", "SupplierInvoiceController.Get", "SupplierInvoiceController.OpenReceiptLines",
            // TASK-MM-049: vendor returns are read on their own screen (BC-BR-214)
            "VendorReturnController.Search", "VendorReturnController.Get", "VendorReturnController.ReturnableLines",
            // TASK-SD-065: sales returns are read on their own screen (BC-BR-214)
            "SalesReturnController.Search", "SalesReturnController.Get", "SalesReturnController.ReturnableLines",
            "ApPaymentController.Search", "ApPaymentController.Get", "ApPaymentController.OpenInvoices",
            "ArReceiptController.Search", "ArReceiptController.Get", "ArReceiptController.OpenInvoices",
            // TASK-SD-039: the window's path picks the invoice or the receipt apply screen; the history is the receipt screen's
            "CreditApplicationController.Get", "CreditApplicationController.History",
            "PurchaseOrderController.PrintPdf", "PurchaseOrderController.PrintXlsx",
            "SalesOrderController.Search", "SalesOrderController.Get", "SalesOrderController.LineDefaults", "SalesOrderController.DiscountRates",
            "SalesOrderController.PrintSalesOrder", "SalesOrderController.PrintPickingList", "SalesOrderController.PrintSetComponentList",
            // TASK-SD-067: quotation import of the sales order screen (SD-BR-657)
            "SalesOrderController.OpenQuotationLines",
            // TASK-SD-069: cart import of the sales order screen (SD-BR-601)
            "SalesOrderController.CartLines",
            "ShipmentController.Search", "ShipmentController.Get", "ShipmentController.OpenOrderLines", "ShipmentController.UnbilledLines",
            "ShipmentController.UnshippedInvoiceLines", "ShipmentController.Pallets", "ShipmentController.Print",
            "SalesInvoiceController.Search", "SalesInvoiceController.Get", "SalesInvoiceController.OpenOrderLines",
            "SalesInvoiceController.PrintInvoice", "SalesInvoiceController.PrintTaxInvoice",
            // TASK-MM-022: the first report screen guards its reads with its menu (BC-BR-214)
            "InventoryStatementController.GetSummary", "InventoryStatementController.SummaryPdf", "InventoryStatementController.SummaryXlsx",
            "InventoryStatementController.GetDetail", "InventoryStatementController.DetailPdf", "InventoryStatementController.DetailXlsx",
            // TASK-CORE-142: the on-hand search (MCP stock_on_hand) uses the inventory statement menu
            "OnHandController.Search",
            // TASK-SD-011: the detail is a view of the open sales order screen, so it uses that screen's menu
            "OpenSalesOrderController.GetSummary", "OpenSalesOrderController.SummaryPdf", "OpenSalesOrderController.SummaryXlsx",
            "OpenSalesOrderController.GetDetail", "OpenSalesOrderController.DetailPdf", "OpenSalesOrderController.DetailXlsx",
            // TASK-SD-016: every view of the sales analysis uses that screen's menu
            "SalesAnalysisController.Customer", "SalesAnalysisController.CustomerDetail", "SalesAnalysisController.Item",
            "SalesAnalysisController.Item2", "SalesAnalysisController.ItemCustomer", "SalesAnalysisController.ItemDetail",
            "SalesAnalysisController.Rep", "SalesAnalysisController.RepDetail", "SalesAnalysisController.Class",
            "SalesAnalysisController.PrintPdf", "SalesAnalysisController.PrintXlsx",
            // TASK-SD-013: the detail is a view of the lost sales order screen, so it uses that screen's menu
            "LostSalesOrderController.GetSummary", "LostSalesOrderController.SummaryPdf", "LostSalesOrderController.SummaryXlsx",
            "LostSalesOrderController.GetDetail", "LostSalesOrderController.DetailPdf", "LostSalesOrderController.DetailXlsx",
            // TASK-SD-041: the AR aging detail is a view of the AR aging screen
            "ArAgingController.GetSummary", "ArAgingController.SummaryPdf", "ArAgingController.GetDetail", "ArAgingController.DetailPdf",
            // TASK-SD-050
            "OpenBalanceController.Get", "OpenBalanceController.Pdf",
            // TASK-SD-058
            "CustomerListController.Get", "CustomerListController.Pdf", "CustomerListController.Xlsx",
            // TASK-SD-061: the US Sales Tax report guards its reads with its menu
            "SalesTaxController.Get", "SalesTaxController.Pdf",
            // TASK-SD-057
            "CustomerCenterController.Get", "CustomerCenterController.Pdf", "CustomerCenterController.Xlsx",
            // TASK-SD-052
            "MonthlyReportController.Get", "MonthlyReportController.Pdf",
            // TASK-SD-051
            "DailyReportController.Get", "DailyReportController.Pdf",
            // TASK-MM-033: the AP status report guards its reads with its menu
            "ApStatusController.GetLines", "ApStatusController.LinesPdf",
            // TASK-SD-046: the customer payment list guards its reads with its menu
            "CustomerPaymentController.GetLines", "CustomerPaymentController.LinesPdf",
            // TASK-SD-043: the AR status report guards its reads with its menu
            "ArStatusController.GetLines", "ArStatusController.LinesPdf",
            // TASK-MM-037: the item transaction report guards its reads with its menu
            "ItemTransactionController.Get", "ItemTransactionController.Pdf",
            // TASK-MM-038
            "VendorCenterController.Get", "VendorCenterController.Pdf",
            // TASK-MM-039: the vendor transaction report and its PDF
            "VendorTransactionController.Get", "VendorTransactionController.Pdf",
            // TASK-SD-049: the customer transaction report and its PDF
            "CustomerTransactionController.Get", "CustomerTransactionController.Pdf",
            "CreditMemoController.Search", "CreditMemoController.Get", "CreditMemoController.PrintCreditMemo", "CreditMemoController.PrintTaxInvoice",
            // TASK-MM-042: the KR purchase VAT report guards its reads with its menu
            "VatPurchaseController.Get", "VatPurchaseController.Csv", "VatPurchaseController.Pdf",
            // TASK-SD-062: the KR sales VAT report guards its reads with its menu
            "VatSalesController.Get", "VatSalesController.Csv", "VatSalesController.Pdf",
            // TASK-SD-009: the closing list is for the users the closing menu is assigned to (SD-UC-005)
            "SalesOrderClosingController.List",
            // TASK-SD-047: the statements are a view of the customer statement screen
            "CustomerStatementController.GetSummary", "CustomerStatementController.SummaryPdf",
            "CustomerStatementController.GetDetail", "CustomerStatementController.DetailPdf",
            // TASK-SD-044: the customer balance detail is a view of the customer balance screen
            "CustomerBalanceController.GetSummary", "CustomerBalanceController.SummaryPdf", "CustomerBalanceController.GetDetail",
            "CustomerBalanceController.DetailPdf",
            // TASK-SD-033: the item catalog is for the users the catalog menu is assigned to (SD-UC-028)
            "ItemCatalogController.Get",
            // TASK-CORE-105: the alternate item list opens only from a catalog card, so it uses the catalog menu (BC-BR-214)
            "AlternateItemListController.Get",
            // TASK-SD-067: quotations are for the users the quotation menu is assigned to (SD-UC-053)
            "QuotationController.Search", "QuotationController.Get", "QuotationController.Print",
            // TASK-SD-028: the monthly average sales detail is a view of the monthly average sales screen
            "MonthlyAverageSalesController.GetSummary", "MonthlyAverageSalesController.SummaryPdf", "MonthlyAverageSalesController.SummaryXlsx",
            "MonthlyAverageSalesController.GetDetail", "MonthlyAverageSalesController.DetailPdf", "MonthlyAverageSalesController.DetailXlsx",
            // TASK-SD-024: every row basis is a view of the period sales screen, so all use that screen's menu
            "PeriodSalesController.GetByClass", "PeriodSalesController.ByClassPdf",
            "PeriodSalesController.GetByCustomerRegionClass", "PeriodSalesController.ByCustomerRegionClassPdf",
            "PeriodSalesController.GetByRegionClass", "PeriodSalesController.ByRegionClassPdf",
            "PeriodSalesController.GetByClassRegion", "PeriodSalesController.ByClassRegionPdf",
            "PeriodSalesController.GetByCustomer", "PeriodSalesController.ByCustomerPdf",
            "PeriodSalesController.GetByRegion", "PeriodSalesController.ByRegionPdf",
            "PeriodSalesController.GetByRep", "PeriodSalesController.ByRepPdf",
            // TASK-SD-015: the Credit Memo reason report guards its reads with its menu
            "CreditMemoReasonController.GetSummary", "CreditMemoReasonController.SummaryPdf", "CreditMemoReasonController.SummaryXlsx",
            // TASK-MM-029: the stock reconciliation reads guard with its screen menu
            "StockReconciliationController.Search", "StockReconciliationController.Pdf",
            // TASK-CORE-101: the company list belongs to the company management area (BC-BR-301)
            "CompanyController.List",
            // TASK-BC-031: the customer name change preview is for the users the name change menu is assigned to (SD-BR-313)
            "CustomerNameChangeController.Preview",
            // TASK-BC-033: users the cart menu is assigned to read their cart (BC-UC-017)
            "CartController.Summary",
            // TASK-MM-024: the vendor balance detail is a view of the vendor balance screen
            "VendorBalanceController.GetSummary", "VendorBalanceController.SummaryPdf", "VendorBalanceController.GetDetail",
            "VendorBalanceController.DetailPdf",
            // TASK-MM-032: the AP aging report guards its reads with its menu
            "ApAgingController.GetSummary", "ApAgingController.SummaryPdf",
            // TASK-MM-003: the source list, its export and the saved simulations are the purchase simulation screen's (MM-UC-002)
            "PurchaseSimulationController.Sources", "PurchaseSimulationController.SourcesXlsx", "PurchaseSimulationController.Search",
            "PurchaseSimulationController.Get",
            // TASK-MM-013: the back order list guards its read with its menu
            "BackOrderListController.List",
            // TASK-MM-020: the inventory aging detail is a view of the inventory aging screen
            "InventoryAgingController.GetSummary", "InventoryAgingController.SummaryPdf", "InventoryAgingController.GetDetail",
            "InventoryAgingController.DetailPdf",
            // TASK-MM-017: the item stock list guards its reads with its menu (BC-BR-214)
            "ItemListController.Get", "ItemListController.Pdf", "ItemListController.Xlsx",
            // TASK-BC-039: the cart lines are read with the cart contents menu (BC-UC-020)
            "CartController.GetItems",
            // TASK-BC-036: the set item download guards its reads with its menu (BC-UC-018)
            "SetItemDownloadController.Search", "SetItemDownloadController.Xlsx");
    }
}
