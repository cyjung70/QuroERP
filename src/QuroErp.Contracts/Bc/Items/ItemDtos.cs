using QuroErp.Contracts.Common;

namespace QuroErp.Contracts.Bc.Items;

/// <summary>Item master API routes (BC-UC-009).</summary>
public static class ItemRoutes
{
    /// <summary>GET list (query <see cref="ItemSearchQuery"/>), POST new item.</summary>
    public const string Base = "api/bc/items";

    /// <summary>
    /// GET {Base}/{id}/previous and {Base}/{id}/next: the item before or after it in item class, item code order
    /// (BC-UC-009 basic flow 1). 204 when there is none.
    /// </summary>
    public const string Previous = "previous";
    public const string Next = "next";

    /// <summary>
    /// GET, PUT and DELETE {Base}/{itemCd}/image (BC-UC-010). GET returns the item image or its item group's; PUT uploads one JPEG
    /// as multipart/form-data field ImageFormField.
    /// </summary>
    public const string Image = "image";

    public const string ImageFormField = "file";

    /// <summary>Upload limit (JPEG up to 10 MB, MM-BR-821). The API checks it again.</summary>
    public const int ImageMaxBytes = 10 * 1024 * 1024;

    /// <summary>The image route of one item; the code is escaped for the path.</summary>
    public static string ImageOf(string itemCd) => $"{Base}/{Uri.EscapeDataString(itemCd)}/{Image}";

    /// <summary>Default and largest page size (api.md "기타").</summary>
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 500;
}

/// <summary>
/// One item. MvgCost, OnhandQty and StkVal are read-only: only stock movements change them (MM-BR-804).
/// ItemGroupCd is set by the server (MM-BR-808). LotManagedFrom is the day lot management was turned on, null when off (MM-BR-351).
/// LocationManaged: stock may use Locations other than '*' (MM-BR-713). ShowComponents: Kit and Set documents print the
/// component lines (SD-BR-517).
/// </summary>
public sealed record ItemDto(
    long Id,
    string ItemCd,
    string? ItemName,
    string? ItemName2,
    string? ItemDesc,
    string? ItemType,
    string? Unit,
    string? ItemClass,
    string? ValidFlag,
    decimal UsdPrc,
    decimal SoUsdPrc,
    string? UpcCode,
    string? Location,
    decimal ReorderPoint,
    string? Memo1,
    string? Memo2,
    string? Memo3,
    string? Memo4,
    string? Memo5,
    string? ItemGrade,
    bool Taxable,
    string VatKind,
    string ItemGroupCd,
    decimal MvgCost,
    decimal OnhandQty,
    decimal StkVal,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    DateTimeOffset UpdatedAt,
    string UpdatedBy,
    bool LotManaged = false,
    DateOnly? LotManagedFrom = null,
    bool LocationManaged = false,
    bool ShowComponents = true) : AuditInfo(CreatedAt, CreatedBy, UpdatedAt, UpdatedBy);

/// <summary>A page of items in item class, item code order (the screen's previous and next order).</summary>
public sealed record ItemListDto(IReadOnlyList<ItemDto> Items, int Total);

/// <summary>List conditions. All are optional.</summary>
public sealed class ItemSearchQuery
{
    /// <summary>Item code starts with this (case-insensitive).</summary>
    public string? ItemCd { get; init; }

    /// <summary>Item name or name 2 contains this (case-insensitive).</summary>
    public string? ItemName { get; init; }

    public string? ItemClass { get; init; }

    public string? ValidFlag { get; init; }

    /// <summary>Item code, name or name 2 contains this (case-insensitive). Added for the MCP item tools (mcp-server.md 3장).</summary>
    public string? Query { get; init; }

    /// <summary>ITEM_TYPE minor code, e.g. INVENTORY. Added for the MCP item tools (mcp-server.md 3장).</summary>
    public string? ItemType { get; init; }

    /// <summary>1-based.</summary>
    public int Page { get; init; } = 1;

    public int Size { get; init; } = ItemRoutes.DefaultPageSize;
}

/// <summary>
/// Values a user enters. Code values are Minor codes: ItemType ITEM_TYPE, Unit UNIT, ItemClass ITEM_CLASS,
/// ValidFlag VALID_FLAG, ItemGrade GRADE. VatKind is TAXABLE or EXEMPT (MM-BR-831).
/// </summary>
public abstract record ItemFieldsRequest
{
    public string? ItemName { get; init; }
    public string? ItemName2 { get; init; }
    public string? ItemDesc { get; init; }
    public string? ItemType { get; init; }
    public string? Unit { get; init; }
    public string? ItemClass { get; init; }
    public string? ValidFlag { get; init; }
    public decimal? UsdPrc { get; init; }
    public decimal? SoUsdPrc { get; init; }
    public string? UpcCode { get; init; }
    public string? Location { get; init; }
    public decimal? ReorderPoint { get; init; }
    public string? Memo1 { get; init; }
    public string? Memo2 { get; init; }
    public string? Memo3 { get; init; }
    public string? Memo4 { get; init; }
    public string? Memo5 { get; init; }
    public string? ItemGrade { get; init; }
    public bool? Taxable { get; init; }
    public string? VatKind { get; init; }

    /// <summary>
    /// Keep stock per lot (items with their own stock: Inventory and Set, MM-BR-834). Turning it on leaves the current stock on lot '*'; turning it off needs every
    /// balance on other lots at 0 (MM-BR-351, MM-BR-361). Missing keeps the current setting; a new item starts without it.
    /// </summary>
    public bool? LotManaged { get; init; }

    /// <summary>
    /// Keep stock on Locations (shelves) other than '*'. Turning it on leaves the current stock on '*'; turning it off needs
    /// every balance on other Locations at 0 (MM-BR-718). Only Inventory and Set items (MM-BR-834). Missing keeps the current
    /// setting; a new item starts without it.
    /// </summary>
    public bool? LocationManaged { get; init; }

    /// <summary>
    /// Kit and Set documents print the component lines (SD-BR-517). Stored for every type; only Kit and Set use it. Missing
    /// keeps the current setting; a new item starts with it on.
    /// </summary>
    public bool? ShowComponents { get; init; }
}

/// <summary>
/// New item. Missing ItemType, Unit, ValidFlag and UsdPrc get INVENTORY, EA, Y and 0.01 (MM-BR-802, 803).
/// </summary>
public sealed record CreateItemRequest : ItemFieldsRequest
{
    /// <summary>Upper case, up to 18 characters, unique (MM-BR-801).</summary>
    public string? ItemCd { get; init; }
}

/// <summary>Changed item. The item code cannot change (MM-BR-801).</summary>
public sealed record UpdateItemRequest : ItemFieldsRequest
{
    /// <summary>UpdatedAt of the item as read; 409 Common-E-004 when it changed since.</summary>
    public DateTimeOffset UpdatedAt { get; init; }
}
