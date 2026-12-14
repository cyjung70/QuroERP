using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Home;

namespace QuroErp.Web.Components.Pages;

/// <summary>State of a home step or shortcut (app-shell.md 6); the value is the element's data-state.</summary>
public enum HomeStepState
{
    /// <summary>The screen exists and the user's role has its menu: a link.</summary>
    Ready,

    /// <summary>The screen exists but the user's role has no menu for it.</summary>
    NoPermission,

    /// <summary>The screen is not built yet (phase 2).</summary>
    NotReady,
}

/// <summary>A process step or shortcut on the home page.</summary>
/// <param name="Id">Test ID suffix and resource key part, e.g. purchase-order.</param>
/// <param name="ScreenReady">True once the screen task is done; that task sets it.</param>
public sealed record HomeStep(string Id, string Path, string ResourceKey, bool ScreenReady);

/// <summary>The home page steps and shortcuts (app-shell.md 6), and the rule for their state.</summary>
public static class HomeSteps
{
    private const string ProgramType = "P";

    public static readonly IReadOnlyList<HomeStep> PurchaseFlow =
    [
        new("purchase-order", "/mm/purchase-order", "Home.Step.PurchaseOrder", true),
        new("goods-receipt", "/mm/goods-receipt", "Home.Step.GoodsReceipt", true),
        new("supplier-invoice", "/mm/supplier-invoice", "Home.Step.SupplierInvoice", true),
        new("ap-payment", "/mm/ap-payment", "Home.Step.ApPayment", true),
    ];

    public static readonly IReadOnlyList<HomeStep> SalesFlow =
    [
        new("sales-order", "/sd/sales-order", "Home.Step.SalesOrder", true),
        new("shipment", "/sd/shipment", "Home.Step.Shipment", true),
        new("sales-invoice", "/sd/sales-invoice", "Home.Step.SalesInvoice", true),
        new("ar-receipt", "/sd/ar-receipt", "Home.Step.ArReceipt", true),
    ];

    public static readonly IReadOnlyList<HomeStep> MasterLinks =
    [
        new("item", "/bc/item", "Home.Link.Item", true),
        new("customer", "/sd/customer", "Home.Link.Customer", true),
        new("vendor", "/mm/vendor", "Home.Link.Vendor", true),
        new("stock", "/mm/report-item-list", "Home.Link.Stock", true),
    ];

    public static readonly IReadOnlyList<HomeStep> SettingsLinks =
    [
        new("company", "/bc/company", "Home.Link.Company", true),
    ];

    /// <summary>Not ready until the screen exists; then ready when a P menu of the user opens its path.</summary>
    public static HomeStepState StateOf(HomeStep step, IEnumerable<AuthMenu> menus) =>
        !step.ScreenReady ? HomeStepState.NotReady
        : menus.Any(m => m.Type == ProgramType && SamePath(m.ProgramId, step.Path)) ? HomeStepState.Ready
        : HomeStepState.NoPermission;

    /// <summary>Most count a step badge shows as a number; above it the badge shows "99+" (app-shell.md 7.2).</summary>
    public const int MaxBadgeCount = 99;

    /// <summary>The waiting count of a flow step from the home summary; null for a step without a count or without permission.</summary>
    public static int? CountOf(HomeStep step, HomeStepCountsDto? counts) => counts is null ? null : step.Id switch
    {
        "purchase-order" => counts.PurchaseOrder,
        "goods-receipt" => counts.GoodsReceipt,
        "supplier-invoice" => counts.SupplierInvoice,
        "ap-payment" => counts.ApPayment,
        "shipment" => counts.Shipment,
        "sales-invoice" => counts.SalesInvoice,
        "ar-receipt" => counts.ArReceipt,
        _ => null,
    };

    /// <summary>The badge text: none for no count or 0, the number up to 99, then "99+".</summary>
    public static string? BadgeText(int? count) => count switch
    {
        null or <= 0 => null,
        > MaxBadgeCount => $"{MaxBadgeCount}+",
        _ => count.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>The data-state attribute value.</summary>
    public static string DataState(HomeStepState state) => state switch
    {
        HomeStepState.Ready => "ready",
        HomeStepState.NoPermission => "no-permission",
        _ => "not-ready",
    };

    private static bool SamePath(string? programId, string path) =>
        programId is not null && string.Equals(programId.Trim().TrimEnd('/'), path, StringComparison.OrdinalIgnoreCase);
}
