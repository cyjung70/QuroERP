using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Infrastructure.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Auth;

namespace QuroErp.Infrastructure.Tests.Common.Persistence;

/// <summary>
/// The company filter helper and the reference check with two companies on real PostgreSQL (TASK-CORE-088). Each test rolls back.
/// Until TASK-CORE-102 drops the old one-column keys, the two companies' items need different codes.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class CompanySqlTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    private const string FindItem = "SELECT item_cd FROM bc_item WHERE id = @Id AND company_id = @CompanyId";
    private const string RenameItem = "UPDATE bc_item SET item_cd = @ItemCd WHERE id = @Id AND company_id = @CompanyId";
    private const string DeleteItem = "DELETE FROM bc_item WHERE id = @Id AND company_id = @CompanyId";
    private const string ListItems = "SELECT item_cd FROM bc_item WHERE company_id = @CompanyId ORDER BY item_cd";
    private const string InsertItem = """
        INSERT INTO bc_item (company_id, item_cd, created_by, updated_by) VALUES (@CompanyId, @ItemCd, 't', 't')
        """;

    [DatabaseFact, Trait("Id", "CORE-088-IT-01")]
    public async Task ReadsAndChanges_OnlyTheRowsOfTheGivenCompany()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var (a, b) = await InsertTwoCompaniesWithAnItemEachAsync(uow.Transaction);
        var connection = uow.Transaction.Connection!;

        (await connection.QuerySingleOrDefaultAsync<string>(Cmd(uow.Transaction, FindItem, a.Company, new { Id = a.Item }))).Should().Be("A-ITEM");
        (await connection.QuerySingleOrDefaultAsync<string>(Cmd(uow.Transaction, FindItem, a.Company, new { Id = b.Item }))).Should().BeNull(
            "another company's id is not found");
        (await connection.ExecuteAsync(Cmd(uow.Transaction, RenameItem, a.Company, new { Id = b.Item, ItemCd = "TAKEN" }))).Should().Be(0);
        (await connection.ExecuteAsync(Cmd(uow.Transaction, DeleteItem, a.Company, new { Id = b.Item }))).Should().Be(0);
        (await connection.ExecuteAsync(Cmd(uow.Transaction, RenameItem, a.Company, new { Id = a.Item, ItemCd = "A-RENAMED" }))).Should().Be(1);

        (await connection.QueryAsync<string>(Cmd(uow.Transaction, ListItems, a.Company, null))).Should().Equal("A-RENAMED");
        (await connection.QueryAsync<string>(Cmd(uow.Transaction, ListItems, b.Company, null))).Should().Equal("B-ITEM");
        (await connection.ExecuteAsync(Cmd(uow.Transaction, DeleteItem, b.Company, new { Id = b.Item }))).Should().Be(1);
    }

    [DatabaseFact, Trait("Id", "CORE-088-IT-02")]
    public async Task InsertsEveryRow_WithTheGivenCompany()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var (a, b) = await InsertTwoCompaniesWithAnItemEachAsync(uow.Transaction);
        var connection = uow.Transaction.Connection!;

        await connection.ExecuteAsync(CompanySql.CommandPerRow(
            InsertItem, b.Company, new[] { new { ItemCd = "B-2" }, new { ItemCd = "B-3" } }, uow.Transaction, None));

        (await connection.QueryAsync<string>(Cmd(uow.Transaction, ListItems, b.Company, null))).Should().Equal("B-2", "B-3", "B-ITEM");
        (await connection.QueryAsync<string>(Cmd(uow.Transaction, ListItems, a.Company, null))).Should().Equal("A-ITEM");
    }

    [DatabaseFact, Trait("Id", "CORE-088-IT-03")]
    public async Task ReferenceCheck_ReportsAnotherCompanysIdLikeAMissingOne()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var (a, b) = await InsertTwoCompaniesWithAnItemEachAsync(uow.Transaction);
        var references = db.Get<ICompanyReferenceRepository>();

        (await references.FindMissingAsync(CompanyReference.Item, [b.Item, a.Item, -1, b.Item], a.Company, uow.Transaction, None))
            .Should().Equal(-1, b.Item);
        (await references.FindMissingAsync(CompanyReference.Item, [b.Item], b.Company, uow.Transaction, None)).Should().BeEmpty();
        (await references.FindMissingAsync(CompanyReference.Item, [], a.Company, uow.Transaction, None)).Should().BeEmpty();
    }

    [DatabaseTheory, Trait("Id", "CORE-088-IT-04")]
    [MemberData(nameof(References))]
    public async Task ReferenceCheck_RunsForEveryKind(CompanyReference reference)
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var (a, _) = await InsertTwoCompaniesWithAnItemEachAsync(uow.Transaction);

        (await db.Get<ICompanyReferenceRepository>().FindMissingAsync(reference, [-1], a.Company, uow.Transaction, None))
            .Should().Equal(-1);
    }

    [Fact, Trait("Id", "CORE-088-UT-01")]
    public void ACompanyIdBelowOne_IsRefused()
    {
        var refuse = () => CompanySql.Parameters(0, new { Id = 1L });

        refuse.Should().Throw<ArgumentOutOfRangeException>();
        CompanySql.Parameters(7, new { Id = 3L }).Get<long>(CompanySql.Parameter).Should().Be(7);
    }

    public static TheoryData<CompanyReference> References() => new(Enum.GetValues<CompanyReference>());

    private static CommandDefinition Cmd(IDbTransaction tx, string sql, long companyId, object? args) =>
        CompanySql.Command(sql, companyId, args, tx, None);

    private static async Task<((long Company, long Item) A, (long Company, long Item) B)> InsertTwoCompaniesWithAnItemEachAsync(IDbTransaction tx)
    {
        var companies = (await tx.Connection!.QueryAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('CA', 'A Corp', 'US', 'USD', 'en', 'UTC', 't', 't'), ('CB', 'B Corp', 'US', 'USD', 'en', 'UTC', 't', 't')
            RETURNING id
            """, transaction: tx)).Order().ToList();
        var items = new List<long>();
        foreach (var (company, code) in new[] { (companies[0], "A-ITEM"), (companies[1], "B-ITEM") })
        {
            items.Add(await tx.Connection!.ExecuteScalarAsync<long>(
                CompanySql.Command(InsertItem + " RETURNING id", company, new { ItemCd = code }, tx, None)));
        }
        return ((companies[0], items[0]), (companies[1], items[1]));
    }
}
