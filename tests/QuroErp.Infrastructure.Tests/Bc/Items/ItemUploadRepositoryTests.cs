using Dapper;
using FluentAssertions;
using QuroErp.Application.Bc.Items;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Bc.Items;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Items;

/// <summary>The used item code lookup of the item upload (MM-BR-827). Every test rolls back.</summary>
[Collection(AuthSchemaDefinition.Name)]
public class ItemUploadRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly ItemFields Fields = new(
        "HEX BOLT", null, null, "INVENTORY", "EA", "UPCL", "Y", 1m, 0m, null, null, 0, null, null, null, null, null, null, null, null);

    [DatabaseFact, Trait("Id", "MM-UT-827")]
    public async Task FindExistingCodes_ReturnsOnlyTheCompanysUsedCodesAmongTheGivenOnes()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var other = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('UPL-KR', 'Upload KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);
        var items = db.Get<IItemRepository>();
        var company = db.Company.CompanyId;
        await items.InsertAsync(Item.Create("UPL-A", Fields), "t", company, tx, None);
        await items.InsertAsync(Item.Create("UPL-B", Fields), "t", other, tx, None);

        var used = await items.FindExistingCodesAsync(["UPL-A", "UPL-B", "UPL-C"], company, tx, None);

        used.Should().Equal("UPL-A");
        (await items.FindExistingCodesAsync([], company, tx, None)).Should().BeEmpty();
    }
}
