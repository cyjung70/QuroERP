using QuroErp.Contracts.Bc.Items;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>A group row of one item class on the alternate item group screen (BC-UC-019).</summary>
public sealed class AlternateItemGroupRow
{
    public long Id { get; set; }
    public string? AltItemGroupCd { get; set; }
    public string? AltItemGroupName { get; set; }

    /// <summary>Items in the group; the server refuses to delete a group that has items (MM-BR-814).</summary>
    public long ItemCount { get; set; }

    /// <summary>The row's updatedAt when it was read; null for a new row.</summary>
    public DateTimeOffset? UpdatedAt { get; set; }

    public static AlternateItemGroupRow From(AlternateItemGroupRowDto dto) => new()
    {
        Id = dto.Id,
        AltItemGroupCd = dto.AltItemGroupCd,
        AltItemGroupName = dto.AltItemGroupName,
        ItemCount = dto.ItemCount,
        UpdatedAt = dto.UpdatedAt,
    };

    /// <summary>Grid changes of the item class as one save request; the API normalizes and checks every value (MM-BR-810, 813).</summary>
    public static SaveAlternateItemGroupsRequest ToRequest(string itemClass, BatchChanges<AlternateItemGroupRow> changes) =>
        new(itemClass,
            [.. changes.Added.Select(r => new AlternateItemGroupInsert(r.AltItemGroupCd, r.AltItemGroupName))],
            [.. changes.Updated.Select(r => new AlternateItemGroupUpdate(r.Id, r.AltItemGroupCd, r.AltItemGroupName, r.UpdatedAt!.Value))],
            [.. changes.Deleted.Select(r => new AlternateItemGroupDelete(r.Id, r.UpdatedAt!.Value))]);
}
