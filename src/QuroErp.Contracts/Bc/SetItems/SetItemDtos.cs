namespace QuroErp.Contracts.Bc.SetItems;

/// <summary>Set item composition API routes (BC-UC-013).</summary>
public static class SetItemRoutes
{
    /// <summary>GET ?itemCd= (the set and its components in sequence order), POST batch?itemCd= (grid changes in one transaction).</summary>
    public const string Base = "api/bc/set-items";

    public const string Batch = "batch";

    /// <summary>
    /// GET {Base}/components?itemCd=&amp;page=&amp;size= (set item download, BC-UC-018): a page of every set's components, and
    /// {Base}/components.xlsx?itemCd= every row of the same conditions (SD-BR-510).
    /// </summary>
    public const string Components = "components";

    public const string ComponentsXlsx = "components.xlsx";

    /// <summary>Default and largest page size (api.md "기타").</summary>
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 500;
}

/// <summary>Set item download conditions (BC-UC-018, SD-BR-510). All are optional.</summary>
public sealed class SetComponentSearchQuery
{
    /// <summary>The set code starts with this (case-insensitive). Empty lists every set.</summary>
    public string? ItemCd { get; init; }

    /// <summary>1-based. The XLSX export ignores it.</summary>
    public int Page { get; init; } = 1;

    /// <summary>The XLSX export ignores it.</summary>
    public int Size { get; init; } = SetItemRoutes.DefaultPageSize;
}

/// <summary>A component row of the set item download. Unit is the component item's unit (SD-BR-510).</summary>
public sealed record SetComponentListRowDto(string SetItemCd, int Seq, string ItemCd, string? ItemName, string? Unit, decimal Qty);

/// <summary>A page of component rows in set, sequence order, and the row count of the conditions.</summary>
public sealed record SetComponentListDto(IReadOnlyList<SetComponentListRowDto> Rows, int Total);

/// <summary>A set item and its components. Copying another set (SD-BR-508) reads it here and adds its rows as new rows.</summary>
public sealed record SetItemDto(long ItemId, string ItemCd, string? ItemName, IReadOnlyList<SetComponentDto> Components);

/// <summary>A component row (sd_bom). Seq is set by the server and is the display order (SD-BR-505).</summary>
public sealed record SetComponentDto(
    long Id, int Seq, long ItemId, string ItemCd, string? ItemName, string? Unit, decimal Qty, DateTimeOffset UpdatedAt);

/// <summary>An added or changed component row of the set in the query. A change may replace the component and the qty.</summary>
/// <param name="Id">Null for an added row.</param>
/// <param name="UpdatedAt">The value read, for a changed row (409 when someone saved first).</param>
public sealed record SetComponentRowRequest(long? Id, string? ItemCd, decimal Qty, DateTimeOffset? UpdatedAt);

/// <summary>A deleted component row.</summary>
public sealed record SetComponentDeleteRequest(long Id, DateTimeOffset UpdatedAt);
