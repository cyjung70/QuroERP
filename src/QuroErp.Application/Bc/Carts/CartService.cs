using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Bc.Carts;
using QuroErp.Domain.Bc.Carts;

namespace QuroErp.Application.Bc.Carts;

/// <summary>
/// Cart content (BC-UC-020). Read only. The cart is the signed-in user the caller passes in, never a user from the request
/// (SD-BR-601).
/// </summary>
public sealed class CartService(ICartRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    /// <summary>My cart lines of one cart number, or of every cart number when cartNo is null, in the order of SD-BR-605.</summary>
    public async Task<IReadOnlyList<CartItemDto>> ListItemsAsync(long appUserId, int? cartNo, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var lines = await repository.FindLinesAsync(appUserId, cartNo, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. CartContent.Rows(lines, appUserId, cartNo)
            .Select(r => new CartItemDto(r.RowNo, r.Line.CartNo, r.Line.Seq, r.Line.ItemId, r.Line.ItemCd, r.Line.ItemName, r.Line.Qty))];
    }
}
