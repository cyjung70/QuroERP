using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Domain.Bc.Items;

namespace QuroErp.Application.Bc.Items;

/// <summary>The alternate item list of a catalog card (BC-UC-021, SD-BR-608, SD-BR-602). Read only.</summary>
public sealed class AlternateItemListService(IAlternateItemListRepository items, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    public const string NotFoundCode = "Common-E-006";

    /// <summary>The other item groups of the alternate item group; empty when there are none (SD-BR-608).</summary>
    /// <param name="excludeItemGroup">The current item group, left out of the list; trimmed and upper-cased like item codes.</param>
    /// <exception cref="NotFoundException">Common-E-006 when the group does not exist in the company.</exception>
    public async Task<IReadOnlyList<AlternateItemListRowDto>> GetAsync(
        long alternateItemGroupId, string? excludeItemGroup, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        if (!await items.GroupExistsAsync(alternateItemGroupId, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new NotFoundException(NotFoundCode, alternateItemGroupId);
        }

        var candidates = await items.FindItemsAsync(alternateItemGroupId, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        var exclude = string.IsNullOrWhiteSpace(excludeItemGroup) ? null : excludeItemGroup.Trim().ToUpperInvariant();
        return AlternateItemListRules.Build(candidates, exclude).Select(ToDto).ToList();
    }

    private static AlternateItemListRowDto ToDto(AlternateItemListRow r) =>
        new(r.ItemGroupCd, r.ItemClass, r.RItem?.ItemCd, r.RItem?.SoUsdPrc, r.RItem?.OnhandQty,
            r.GItem?.ItemCd, r.GItem?.SoUsdPrc, r.GItem?.OnhandQty, r.CanAddToCart);
}
