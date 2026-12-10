using System.Data;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Catalog;
using QuroErp.Domain.Sd.Catalog;

namespace QuroErp.Application.Sd.Catalog;

/// <summary>Reads of the item catalog (SD-UC-028). Every read is the signed-in company's.</summary>
public interface IItemCatalogRepository
{
    /// <summary>
    /// Every item of each item group that has at least one item matching the filter (SD-BR-606), with its stock summed over every
    /// warehouse and whether it has an image. In no order.
    /// </summary>
    Task<IReadOnlyList<ItemCatalogItem>> FindGroupItemsAsync(
        ItemCatalogFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>Item catalog (SD-UC-028): item group cards, 18 per page (SD-BR-606, SD-BR-607, SD-BR-602). Read only.</summary>
public sealed class ItemCatalogService(IItemCatalogRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    /// <summary>The cards of the asked page and the page list.</summary>
    public async Task<ItemCatalogPageDto> GetPageAsync(ItemCatalogQuery query, CancellationToken cancellationToken)
    {
        var filter = ItemCatalog.Filter(query.ItemClass, query.ItemCd, query.ItemNm, query.CvalidFlag);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var items = await repository.FindGroupItemsAsync(filter, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var cards = ItemCatalog.Cards(items);
        var page = ItemCatalog.PageOf(query.Page);
        return new ItemCatalogPageDto(
            page,
            ItemCatalog.PageSize,
            cards.Count,
            [.. ItemCatalog.Pages(cards).Select(p => new ItemCatalogPageRangeDto(p.Page, p.FirstGroupCd, p.LastGroupCd))],
            [.. ItemCatalog.Page(cards, page).Select(ToDto)]);
    }

    private static ItemCatalogCardDto ToDto(ItemCatalogCard card) =>
        new(card.ItemGroupCd, card.ItemClass, card.HasImage, card.CartItemCd, card.AlternateItemGroupId,
            [.. card.Items.Select(i => new ItemCatalogItemDto(
                i.Id, i.ItemCd, i.ItemName, i.ItemClass, i.Plating, i.SoUsdPrc, i.OnhandQty, ItemCatalog.IsNotInUse(i)))]);
}
