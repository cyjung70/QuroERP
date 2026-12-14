using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Common.DocumentNumbers;

/// <summary>
/// DocumentNumberService on sys_document_number, real PostgreSQL (SD-BR-006). Every test uses its own prefix so
/// tests sharing the schema never share a counter.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class DocumentNumberRepositoryTests(AuthSchemaFixture db)
{
    private static readonly DateOnly Day = new(2026, 10, 27);

    [DatabaseFact, Trait("Id", "CORE-007-IT-01"), Trait("Rule", "SD-BR-006")]
    public async Task NextAsync_ConcurrentTransactions_NeverIssueTheSameNumber()
    {
        var format = NewFormat();

        // The counter row does not exist yet, so the transactions also race to create it
        var batches = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(CancellationToken.None);
            var issued = await Service().NextAsync(format, [Day, Day, Day], "kim", uow.Transaction, CancellationToken.None);
            await uow.CommitAsync(CancellationToken.None);
            return issued;
        }));

        var all = batches.SelectMany(b => b).ToList();
        all.Should().OnlyHaveUniqueItems();
        all.Order(StringComparer.Ordinal).Should().Equal(
            Enumerable.Range(1, 24).Select(i => $"{Head(format)}{i:D6}"));
        batches.Should().OnlyContain(b => b.SequenceEqual(b.Order(StringComparer.Ordinal)), "one transaction holds the counter for all its numbers");
    }

    [DatabaseFact, Trait("Id", "CORE-007-IT-02"), Trait("Rule", "SD-BR-006")]
    public async Task NextAsync_SecondTransaction_WaitsForTheFirstToEnd()
    {
        var format = NewFormat();
        var units = db.Get<IUnitOfWorkFactory>();
        await using var first = await units.BeginAsync(CancellationToken.None);
        var firstNo = await Service().NextAsync(format, Day, "first", first.Transaction, CancellationToken.None);

        var second = Task.Run(async () =>
        {
            await using var uow = await units.BeginAsync(CancellationToken.None);
            var no = await Service().NextAsync(format, Day, "second", uow.Transaction, CancellationToken.None);
            await uow.CommitAsync(CancellationToken.None);
            return no;
        });
        await Task.Delay(500);
        second.IsCompleted.Should().BeFalse("the second transaction waits on the sys_document_number row lock");
        await first.CommitAsync(CancellationToken.None);

        (firstNo, await second).Should().Be(($"{Head(format)}000001", $"{Head(format)}000002"));
    }

    [DatabaseFact, Trait("Id", "CORE-007-IT-03"), Trait("Rule", "SD-BR-006")]
    public async Task NextAsync_RolledBackSave_GivesTheNumberBack()
    {
        var format = NewFormat();
        var units = db.Get<IUnitOfWorkFactory>();
        await using (var failed = await units.BeginAsync(CancellationToken.None))
        {
            await Service().NextAsync(format, Day, "kim", failed.Transaction, CancellationToken.None);
            await failed.RollbackAsync(CancellationToken.None);
        }

        await using var uow = await units.BeginAsync(CancellationToken.None);
        var issued = await Service().NextAsync(format, Day, "kim", uow.Transaction, CancellationToken.None);

        issued.Should().Be($"{Head(format)}000001");
    }

    [DatabaseFact, Trait("Id", "CORE-007-IT-04"), Trait("Rule", "SD-BR-006")]
    public async Task NextAsync_EachPeriodAndContinuousFormat_HasItsOwnRow()
    {
        var monthly = NewFormat();
        var continuous = monthly with { RestartsMonthly = false };
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(CancellationToken.None);

        await Service().NextAsync(monthly, [Day, Day.AddMonths(-1)], "kim", uow.Transaction, CancellationToken.None);
        await Service().NextAsync(continuous, [Day, Day.AddMonths(-1)], "kim", uow.Transaction, CancellationToken.None);

        var rows = await uow.Transaction.Connection!.QueryAsync<(string Period, string TransNo)>(
            "SELECT period, trans_no FROM sys_document_number WHERE trans_type = @Prefix ORDER BY period",
            new { monthly.Prefix }, uow.Transaction);
        rows.Should().Equal(("", $"{monthly.Prefix}000002"), ("2609", $"{monthly.Prefix}2609000001"), ("2610", $"{monthly.Prefix}2610000001"));
    }

    [DatabaseFact, Trait("Id", "CORE-089-IT-01"), Trait("Rule", "SD-BR-006")]
    public async Task NextAsync_TwoCompanies_EachStartAtOne_AndCountOnTheirOwn()
    {
        var format = NewFormat();
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(CancellationToken.None);
        var companies = (await uow.Transaction.Connection!.QueryAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('NUM-A', 'A Corp', 'US', 'USD', 'en', 'UTC', 't', 't'), ('NUM-B', 'B Corp', 'KR', 'KRW', 'ko', 'Asia/Seoul', 't', 't')
            RETURNING id
            """, transaction: uow.Transaction)).Order().ToList();
        DocumentNumberService In(long company) => new(db.Get<IDocumentNumberRepository>(), new FixedCompany(company));

        var a = await In(companies[0]).NextAsync(format, [Day, Day], "kim", uow.Transaction, CancellationToken.None);
        var b = await In(companies[1]).NextAsync(format, Day, "lee", uow.Transaction, CancellationToken.None);
        var aAgain = await In(companies[0]).NextAsync(format, Day, "kim", uow.Transaction, CancellationToken.None);

        a.Should().Equal($"{Head(format)}000001", $"{Head(format)}000002");
        b.Should().Be($"{Head(format)}000001", "the other company has its own counter");
        aAgain.Should().Be($"{Head(format)}000003");
        var rows = await uow.Transaction.Connection!.QueryAsync<(long CompanyId, string TransNo)>(
            "SELECT company_id, trans_no FROM sys_document_number WHERE trans_type = @Prefix ORDER BY company_id",
            new { format.Prefix }, uow.Transaction);
        rows.Should().Equal((companies[0], $"{Head(format)}000003"), (companies[1], $"{Head(format)}000001"));
    }

    [DatabaseFact, Trait("Id", "CORE-032-IT-01"), Trait("Rule", "SD-BR-006")]
    public async Task NextAsync_MigratedFiveDigitCounter_ConcurrentTransactionsContinueAfterItWithoutOverlap()
    {
        var format = NewFormat();
        var units = db.Get<IUnitOfWorkFactory>();
        // Migration left 41 legacy 5-digit numbers in this period and the counter on the last one
        var legacy = Enumerable.Range(1, 41).Select(i => $"{Head(format)}{i:D5}").ToList();
        await using (var migration = await units.BeginAsync(CancellationToken.None))
        {
            (await db.Get<IDocumentNumberRepository>().TryCreateAsync(
                format.Prefix, format.Period(Day), legacy[^1], "migration", db.Company.CompanyId, migration.Transaction,
                CancellationToken.None)).Should().BeTrue();
            await migration.CommitAsync(CancellationToken.None);
        }

        var batches = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var uow = await units.BeginAsync(CancellationToken.None);
            var issued = await Service().NextAsync(format, [Day, Day, Day], "kim", uow.Transaction, CancellationToken.None);
            await uow.CommitAsync(CancellationToken.None);
            return issued;
        }));

        var issuedAll = batches.SelectMany(b => b).ToList();
        issuedAll.Should().OnlyHaveUniqueItems().And.NotIntersectWith(legacy);
        issuedAll.Order(StringComparer.Ordinal).Should().Equal(Enumerable.Range(42, 24).Select(i => $"{Head(format)}{i:D6}"));
        legacy.Concat(issuedAll).Should().OnlyHaveUniqueItems("5-digit and 6-digit numbers live side by side in the period");
    }

    private sealed class FixedCompany(long companyId) : QuroErp.Application.Common.Auth.ICompanyContext
    {
        public long CompanyId { get; } = companyId;
    }

    private static string Head(DocumentNumberFormat format) => format.Prefix + format.Period(Day);

    private static DocumentNumberFormat NewFormat() => new($"T{Guid.NewGuid():N}"[..8], 6, RestartsMonthly: true);

    private DocumentNumberService Service() => new(db.Get<IDocumentNumberRepository>(), db.Company);
}
