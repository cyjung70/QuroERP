using QuroErp.Contracts.Bc.PurchasePrices;
using QuroErp.Contracts.Common;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>A row of one price group on the purchase price screen (BC-UC-015).</summary>
public sealed class PurchasePriceRow
{
    public long Id { get; set; }
    public string? ItemCd { get; set; }

    /// <summary>Filled from the item lookup when the code is typed or picked, and from the server after a search.</summary>
    public string? ItemName { get; set; }

    public decimal? PurchasePrc { get; set; }

    /// <summary>The item's standard purchase price, read only (MM-BR-905).</summary>
    public decimal? StdPrc { get; set; }

    /// <summary>The row's updatedAt when it was read; null for a new row.</summary>
    public DateTimeOffset? UpdatedAt { get; set; }

    public static PurchasePriceRow From(PurchasePriceDto dto) => new()
    {
        Id = dto.Id,
        ItemCd = dto.ItemCd,
        ItemName = dto.ItemName,
        PurchasePrc = dto.PurchasePrc,
        StdPrc = dto.StdPrc,
        UpdatedAt = dto.UpdatedAt,
    };

    /// <summary>
    /// Grid changes as one batch request. Loaded rows always have updatedAt. A blank price goes as 0, which the API rejects as
    /// MM-E-903 with the row's item code; the API normalizes and checks every value.
    /// </summary>
    public static BatchRequest<PurchasePriceRowRequest, PurchasePriceDeleteRequest> ToRequest(BatchChanges<PurchasePriceRow> changes) =>
        new(
            [.. changes.Added.Select(r => new PurchasePriceRowRequest(null, r.ItemCd, r.PurchasePrc ?? 0, null))],
            [.. changes.Updated.Select(r => new PurchasePriceRowRequest(r.Id, r.ItemCd, r.PurchasePrc ?? 0, r.UpdatedAt))],
            [.. changes.Deleted.Select(r => new PurchasePriceDeleteRequest(r.Id, r.UpdatedAt!.Value))]);
}
