using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Bc.Carts;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Bc.Carts;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Carts;

/// <summary>
/// Cart reads on real PostgreSQL (BC-UC-020, TASK-BC-039). Each test writes two users with cart lines in one transaction that is
/// rolled back, then reads them with the repository and the rules the service uses.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class CartContentRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    private ICartRepository Repository => db.Get<ICartRepository>();

    [DatabaseFact, Trait("Id", "BC-UC-020-T01"), Trait("Id", "SD-UT-601"), Trait("Rule", "SD-BR-601")]
    public async Task FindLines_ReadsOnlyTheUsersLines_OfTheCompany()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var mine = await Repository.FindLinesAsync(data.Me, null, db.Company.CompanyId, tx, None);
        var others = await Repository.FindLinesAsync(data.Other, null, db.Company.CompanyId, tx, None);
        var otherCompany = await Repository.FindLinesAsync(data.Me, null, db.Company.CompanyId + 1_000_000, tx, None);

        mine.Should().HaveCount(4).And.OnlyContain(l => l.AppUserId == data.Me);
        others.Select(l => l.Qty).Should().Equal(9m);
        otherCompany.Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "BC-UC-020-T02"), Trait("Id", "BC-UC-020-T03"), Trait("Id", "SD-UT-605"), Trait("Rule", "SD-BR-605")]
    public async Task FindLines_ByCartNumber_InCartItemAndSequenceOrder_WithTheItemCodeAndName()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var data = await SeedAsync(tx);

        var one = await Repository.FindLinesAsync(data.Me, 1, db.Company.CompanyId, tx, None);
        var all = CartContent.Rows(await Repository.FindLinesAsync(data.Me, null, db.Company.CompanyId, tx, None), data.Me, null);

        one.Select(l => (l.CartNo, l.ItemCd, l.Seq)).Should().Equal(
            (1, data.Prefix + "A", 3), (1, data.Prefix + "B", 1), (1, data.Prefix + "B", 2));
        one[0].ItemName.Should().Be("Bolt");
        all.Select(r => (r.RowNo, r.Line.CartNo, r.Line.Seq, r.Line.Qty)).Should().Equal(
            (1, 1, 3, 3m), (2, 1, 1, 1m), (3, 1, 2, 2m), (4, 2, 1, 4m));
    }

    private async Task<(long Me, long Other, string Prefix)> SeedAsync(IDbTransaction tx)
    {
        var prefix = "CT" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var connection = tx.Connection!;
        const string InsertUser = """
            INSERT INTO sys_app_user (company_id, userid, password_hash, created_by, updated_by)
            VALUES (@Company, @UserId, 'x', 't', 't')
            RETURNING id
            """;
        long[] users =
        [
            await connection.QuerySingleAsync<long>(InsertUser, new { Company = db.Company.CompanyId, UserId = prefix.ToLowerInvariant() + "-me" }, tx),
            await connection.QuerySingleAsync<long>(InsertUser, new { Company = db.Company.CompanyId, UserId = prefix.ToLowerInvariant() + "-other" }, tx),
        ];
        await connection.ExecuteAsync(
            """
            WITH a AS (INSERT INTO bc_item (company_id, item_cd, item_name, type, created_by, updated_by)
                       VALUES (@Company, @Prefix || 'A', 'Bolt', 'INVENTORY', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_item (company_id, item_cd, item_name, type, created_by, updated_by)
                       VALUES (@Company, @Prefix || 'B', 'Nut', 'INVENTORY', 't', 't') RETURNING id)
            INSERT INTO bc_cart_item (company_id, app_user_id, cart_no, seq, item_id, qty, created_by, updated_by)
            SELECT @Company, @Me, 1, 1, b.id, 1, 't', 't' FROM b
            UNION ALL SELECT @Company, @Me, 1, 2, b.id, 2, 't', 't' FROM b
            UNION ALL SELECT @Company, @Me, 1, 3, a.id, 3, 't', 't' FROM a
            UNION ALL SELECT @Company, @Me, 2, 1, a.id, 4, 't', 't' FROM a
            UNION ALL SELECT @Company, @Other, 1, 1, a.id, 9, 't', 't' FROM a
            """,
            new { Company = db.Company.CompanyId, Prefix = prefix, Me = users[0], Other = users[1] },
            tx);
        return (users[0], users[1], prefix);
    }
}
