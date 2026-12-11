using QuroErp.Contracts.Bc.Items;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>
/// An item row on the alternate item screen (BC-UC-012). A row is an item of the group: <see cref="Id"/> is the item read from
/// the server (0 for a new row), <see cref="ItemCd"/> is the item on the row now.
/// </summary>
public sealed class AlternateItemRow
{
    public long Id { get; set; }

    public string? ItemCd { get; set; }

    /// <summary>Filled from the item lookup when the code is typed or picked, and from the server after a search.</summary>
    public string? ItemName { get; set; }

    public static AlternateItemRow From(AlternateItemDto dto) => new() { Id = dto.Id, ItemCd = dto.ItemCd, ItemName = dto.ItemName };

    /// <summary>
    /// Grid changes as one save of the group (MM-BR-811, MM-BR-813): added rows bring items in by code, a changed row takes its read
    /// item out and brings the typed one in, deleted rows take items out. The API checks every row again (MM-BR-812).
    /// </summary>
    public static SaveAlternateItemsRequest ToRequest(
        long groupId, DateTimeOffset updatedAt, BatchChanges<AlternateItemRow> changes, bool moveConfirmed) =>
        new(
            groupId,
            [.. changes.Added.Select(r => r.ItemCd)],
            [.. changes.Updated.Select(r => new UpdatedAlternateItemRow(r.Id, r.ItemCd))],
            [.. changes.Deleted.Select(r => r.Id)],
            moveConfirmed,
            updatedAt);
}
