using System.Data;
using Dapper;
using QuroErp.Application.Bc.Carts;
using QuroErp.Domain.Bc.Carts;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Carts;

/// <summary>bc_cart_item rows of one user and cart number (BC-UC-017, SD-BR-601~604).</summary>
internal sealed class CartRepository : ICartRepository
{
    private const string SelectTotals = """
        SELECT COALESCE(sum(qty), 0) AS total_qty, count(*)::int AS line_count
        FROM bc_cart_item
        WHERE company_id = @CompanyId AND app_user_id = @AppUserId AND cart_no = @CartNo
        """;

    private const string SelectGroupItems = """
        SELECT id, item_cd, plating, valid_flag
        FROM bc_item
        WHERE company_id = @CompanyId AND item_group_cd = @ItemGroupCd
        """;

    // A transaction-scoped advisory lock per company, user and cart number: an empty cart has no row to lock (SD-BR-603)
    private const string Lock =
        "SELECT pg_advisory_xact_lock(hashtext('bc_cart_item:' || @CompanyId || ':' || @AppUserId || ':' || @CartNo))";

    private const string SelectMaxSeq = """
        SELECT max(seq) FROM bc_cart_item WHERE company_id = @CompanyId AND app_user_id = @AppUserId AND cart_no = @CartNo
        """;

    private const string Insert = """
        INSERT INTO bc_cart_item (company_id, app_user_id, cart_no, seq, item_id, qty, created_by, updated_by)
        VALUES (@CompanyId, @AppUserId, @CartNo, @Seq, @ItemId, @Qty, @UserId, @UserId)
        """;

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

    private const string Clear = "DELETE FROM bc_cart_item WHERE company_id = @CompanyId AND app_user_id = @AppUserId AND cart_no = @CartNo";

    public async Task<CartTotals> GetTotalsAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.QuerySingleAsync<CartTotals>(CompanySql.Command(
            SelectTotals, companyId, new { AppUserId = appUserId, CartNo = cartNo }, transaction, cancellationToken));

    public async Task<IReadOnlyList<CartCandidate>> FindGroupItemsAsync(
        string itemGroupCd, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<CartCandidate>(CompanySql.Command(
            SelectGroupItems, companyId, new { ItemGroupCd = itemGroupCd }, transaction, cancellationToken))).ToList();

    public Task LockAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Lock, companyId, new { AppUserId = appUserId, CartNo = cartNo }, transaction, cancellationToken));

    public Task<int?> GetMaxSeqAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<int?>(CompanySql.Command(
            SelectMaxSeq, companyId, new { AppUserId = appUserId, CartNo = cartNo }, transaction, cancellationToken));

    public Task InsertAsync(NewCartLine line, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Insert,
            companyId,
            new { line.AppUserId, line.CartNo, line.Seq, line.ItemId, line.Qty, UserId = createdBy },
            transaction,
            cancellationToken));

    public async Task<IReadOnlyList<CartLine>> FindLinesAsync(
        long appUserId, int? cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<CartLine>(CompanySql.Command(
            SelectLines, companyId, new { AppUserId = appUserId, CartNo = cartNo }, transaction, cancellationToken))];

    public Task ClearAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Clear, companyId, new { AppUserId = appUserId, CartNo = cartNo }, transaction, cancellationToken));
}
