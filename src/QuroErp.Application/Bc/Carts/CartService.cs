using System.Globalization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Bc.Carts;
using QuroErp.Domain.Bc.Carts;
using QuroErp.Domain.Common;

namespace QuroErp.Application.Bc.Carts;

/// <summary>
/// The cart window (BC-UC-017, SD-BR-601~604). Every method works on the signed-in user the caller passes in, never on a user from
/// the request (SD-BR-601).
/// </summary>
public sealed class CartService(ICartRepository repository, ICodeValidator codes, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    /// <exception cref="DomainException">Common-E-002 for a cart number that is not a CART_NO code in use.</exception>
    public async Task<CartSummaryDto> GetSummaryAsync(long appUserId, int cartNo, CancellationToken cancellationToken)
    {
        await EnsureCartNoAsync(cartNo, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var totals = await repository.GetTotalsAsync(appUserId, cartNo, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new CartSummaryDto(cartNo, totals.TotalQty, totals.LineCount);
    }

    /// <summary>Adds a new line for the item of the item group (SD-BR-602, SD-BR-603) and returns the cart after the add.</summary>
    /// <exception cref="DomainException">Common-E-002 for the cart number; SD-E-602 (arg: item group code).</exception>
    public async Task<CartSummaryDto> AddAsync(long appUserId, int cartNo, AddCartItemRequest request, string createdBy, CancellationToken cancellationToken)
    {
        await EnsureCartNoAsync(cartNo, cancellationToken);
        var qty = CartRules.EnsureQty(request.ItemGroupCd, request.Qty);
        var groupCd = CartRules.NormalizeItemGroupCd(request.ItemGroupCd);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        IReadOnlyList<CartCandidate> groupItems = groupCd is null
            ? []
            : await repository.FindGroupItemsAsync(groupCd, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var item = CartRules.PickItem(request.ItemGroupCd, groupItems);
        await repository.LockAsync(appUserId, cartNo, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var seq = CartRules.NextSeq(await repository.GetMaxSeqAsync(appUserId, cartNo, companyContext.CompanyId, uow.Transaction, cancellationToken));
        await repository.InsertAsync(
            new NewCartLine(appUserId, cartNo, seq, item.Id, qty), createdBy, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var totals = await repository.GetTotalsAsync(appUserId, cartNo, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new CartSummaryDto(cartNo, totals.TotalQty, totals.LineCount);
    }

    /// <summary>Empties the user's cart of this number; the screen confirms first (SD-BR-604).</summary>
    /// <exception cref="DomainException">Common-E-002 for the cart number.</exception>
    public async Task ClearAsync(long appUserId, int cartNo, CancellationToken cancellationToken)
    {
        await EnsureCartNoAsync(cartNo, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        await repository.LockAsync(appUserId, cartNo, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await repository.ClearAsync(appUserId, cartNo, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    private Task EnsureCartNoAsync(int cartNo, CancellationToken cancellationToken) =>
        codes.EnsureValidAsync(CartRules.CartNoMajorCode, cartNo.ToString(CultureInfo.InvariantCulture), cancellationToken);

    /// <summary>My cart lines of one cart number, or of every cart number when cartNo is null, in the order of SD-BR-605 (BC-UC-020).</summary>
    public async Task<IReadOnlyList<CartItemDto>> ListItemsAsync(long appUserId, int? cartNo, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var lines = await repository.FindLinesAsync(appUserId, cartNo, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. CartContent.Rows(lines, appUserId, cartNo)
            .Select(r => new CartItemDto(r.RowNo, r.Line.CartNo, r.Line.Seq, r.Line.ItemId, r.Line.ItemCd, r.Line.ItemName, r.Line.Qty))];
    }
}
