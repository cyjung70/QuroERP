using System.Data;
using QuroErp.Domain.Bc.Carts;

namespace QuroErp.Application.Bc.Carts;

/// <summary>Cart reads (BC-UC-020). Every read is the signed-in company's.</summary>
public interface ICartRepository
{
    /// <summary>The user's cart lines with their item code and name: of one cart number, or of every cart number when cartNo is null.</summary>
    Task<IReadOnlyList<CartLine>> FindLinesAsync(
        long appUserId, int? cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
