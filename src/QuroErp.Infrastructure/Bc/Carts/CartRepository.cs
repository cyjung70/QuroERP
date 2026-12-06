using System.Data;
using Dapper;
using QuroErp.Application.Bc.Carts;
using QuroErp.Domain.Bc.Carts;

namespace QuroErp.Infrastructure.Bc.Carts;

/// <summary>Cart reads (BC-UC-020). Every read is the signed-in company's and the given user's (SD-BR-601).</summary>
internal sealed class CartRepository : ICartRepository
{
    // SD-BR-605: cart number, item code (a line without an item last) and sequence; the service orders the rows again
    private const string SelectLines = """
        SELECT ci.app_user_id, ci.cart_no, ci.seq, ci.item_id, i.item_cd, i.item_name, ci.qty
        FROM bc_cart_item ci
        LEFT JOIN bc_item i ON i.id = ci.item_id AND i.company_id = ci.company_id
        WHERE ci.company_id = @CompanyId
          AND ci.app_user_id = @AppUserId
          AND (@CartNo::integer IS NULL OR ci.cart_no = @CartNo)
        ORDER BY ci.cart_no, i.item_cd COLLATE "C" NULLS LAST, ci.seq
        """;

    public async Task<IReadOnlyList<CartLine>> FindLinesAsync(
        long appUserId, int? cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<CartLine>(new CommandDefinition(
            SelectLines, new { AppUserId = appUserId, CartNo = cartNo, CompanyId = companyId }, transaction,
            cancellationToken: cancellationToken))];
}
