using Dapper;
using FluentAssertions;
using QuroErp.Application.Bc.Carts;
using QuroErp.Application.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Carts;

/// <summary>Cart lines against PostgreSQL (BC-UC-017). Each test rolls back by not committing.</summary>
[Collection(AuthSchemaDefinition.Name)]
public class CartRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    private const string Seed = """
        INSERT INTO sys_app_user (company_id, userid, password_hash, created_by, updated_by)
        VALUES (@Company, 'it-cart-a', 'x', 's', 's'), (@Company, 'it-cart-b', 'x', 's', 's');
        INSERT INTO bc_item (company_id, item_cd, item_name, type, valid_flag, plating, item_group_cd, created_by, updated_by) VALUES
            (@Company, 'ZCART', 'Cart R', 'INVENTORY', 'Y', 'R', 'ZCART', 't', 't'),
            (@Company, 'ZCARTG', 'Cart G', 'INVENTORY', 'Y', 'G', 'ZCART', 't', 't');
        """;

    [DatabaseFact, Trait("Id", "BC-UC-017-IT-01"), Trait("Rule", "SD-BR-601"), Trait("Rule", "SD-BR-603"), Trait("Rule", "SD-BR-604")]
    public async Task AddReadAndClear_StayInTheUserAndCartNumber()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<ICartRepository>();
        var connection = uow.Transaction.Connection!;
        var company = db.Company.CompanyId;
        await connection.ExecuteAsync(Seed, new { Company = company }, uow.Transaction);
        var a = await connection.ExecuteScalarAsync<long>("SELECT id FROM sys_app_user WHERE userid = 'it-cart-a'", transaction: uow.Transaction);
        var b = await connection.ExecuteScalarAsync<long>("SELECT id FROM sys_app_user WHERE userid = 'it-cart-b'", transaction: uow.Transaction);

        var items = await repository.FindGroupItemsAsync("ZCART", company, uow.Transaction, None);
        var item = items.Single(i => i.ItemCd == "ZCART");
        await repository.LockAsync(a, 1, company, uow.Transaction, None);
        var emptyMax = await repository.GetMaxSeqAsync(a, 1, company, uow.Transaction, None);
        await repository.InsertAsync(new(a, 1, 1, item.Id, 1.5m), "kim", company, uow.Transaction, None);
        await repository.InsertAsync(new(a, 1, 2, item.Id, 2m), "kim", company, uow.Transaction, None);
        await repository.InsertAsync(new(a, 2, 1, item.Id, 4m), "kim", company, uow.Transaction, None);
        await repository.InsertAsync(new(b, 1, 1, item.Id, 8m), "lee", company, uow.Transaction, None);
        var max = await repository.GetMaxSeqAsync(a, 1, company, uow.Transaction, None);
        var totals = await repository.GetTotalsAsync(a, 1, company, uow.Transaction, None);
        var empty = await repository.GetTotalsAsync(a, 3, company, uow.Transaction, None);
        await repository.ClearAsync(a, 1, company, uow.Transaction, None);
        var left = (await connection.QueryAsync<(long AppUserId, int CartNo)>(
            "SELECT app_user_id, cart_no FROM bc_cart_item WHERE app_user_id IN (@A, @B) ORDER BY app_user_id, cart_no",
            new { A = a, B = b }, uow.Transaction)).ToList();

        items.Select(i => (i.ItemCd, i.Plating, i.ValidFlag)).Should().BeEquivalentTo([("ZCART", "R", "Y"), ("ZCARTG", "G", "Y")]);
        emptyMax.Should().BeNull();
        max.Should().Be(2);
        totals.Should().Be(new CartTotals(3.5m, 2));
        empty.Should().Be(new CartTotals(0, 0));
        left.Should().Equal((a, 2), (b, 1));
    }
}
