using Dapper;
using FluentAssertions;
using QuroErp.Application.Bc.Notices;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Bc.Notices;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Notices;

/// <summary>Notices and comments against PostgreSQL (notice-board.md 1, BC-BR-651~656). Each test rolls back by not committing.</summary>
[Collection(AuthSchemaDefinition.Name)]
public class NoticeRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    private const string Seed = """
        INSERT INTO sys_app_user (company_id, userid, username, password_hash, created_by, updated_by)
        VALUES (@Company, 'it-notice-a', 'Notice A', 'x', 's', 's'), (@Company, 'it-notice-b', NULL, 'x', 's', 's');
        """;

    private const string OtherCompany = """
        INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                created_by, updated_by)
        VALUES ('IT-NOTICE', 'Other company', 'US', 'USD', 'en', 'America/New_York', 'DOCUMENT', 't', 't') RETURNING id
        """;

    [DatabaseFact, Trait("Id", "BC-UT-651"), Trait("Rule", "BC-BR-651"), Trait("Rule", "BC-BR-654")]
    public async Task List_PinnedFirstThenNewest_WithAuthorNameAndCommentCount_OnlyOfTheCompany()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<INoticeRepository>();
        var (company, a, b) = await SeedAsync(uow);
        var connection = uow.Transaction.Connection!;
        var other = await connection.ExecuteScalarAsync<long>(OtherCompany, transaction: uow.Transaction);
        var otherUser = await connection.ExecuteScalarAsync<long>(
            "INSERT INTO sys_app_user (company_id, userid, password_hash, created_by, updated_by) VALUES (@Other, 'it-notice-o', 'x', 's', 's') RETURNING id",
            new { Other = other }, uow.Transaction);
        await connection.ExecuteAsync("DELETE FROM bc_notice WHERE company_id = @Company", new { Company = company }, uow.Transaction);

        var old = await repository.InsertAsync(new("Old", "b"), a, "a", company, uow.Transaction, None);
        var pinned = await repository.InsertAsync(new("Pinned", "b"), b, "b", company, uow.Transaction, None);
        await repository.UpdatePinAsync(pinned, true, 1, "admin", company, uow.Transaction, None);
        var newer = await repository.InsertAsync(new("Newer", "b"), a, "a", company, uow.Transaction, None);
        await connection.ExecuteAsync(
            "UPDATE bc_notice SET created_at = created_at - interval '1 day' WHERE company_id = @Company AND id IN (@Old, @Pinned)",
            new { Company = company, Old = old, Pinned = pinned }, uow.Transaction);
        await repository.InsertCommentAsync(newer, "c1", b, "b", company, uow.Transaction, None);
        await repository.InsertCommentAsync(newer, "c2", a, "a", company, uow.Transaction, None);
        var foreign = await repository.InsertAsync(new("Foreign", "b"), otherUser, "o", other, uow.Transaction, None);

        var list = await repository.ListAsync(0, 10, company, uow.Transaction, None);
        var page2 = await repository.ListAsync(1, 1, company, uow.Transaction, None);
        var count = await repository.CountAsync(company, uow.Transaction, None);
        var foreignFromHere = await repository.FindAsync(foreign, false, company, uow.Transaction, None);

        list.Select(n => (n.Id, n.Title, n.AuthorName, n.CommentCount, n.Pinned)).Should().Equal(
            (pinned, "Pinned", "it-notice-b", 0, true), (newer, "Newer", "Notice A", 2, false), (old, "Old", "Notice A", 0, false));
        page2.Select(n => n.Id).Should().Equal(newer);
        count.Should().Be(3);
        foreignFromHere.Should().BeNull();
    }

    [DatabaseFact, Trait("Id", "BC-UT-656"), Trait("Rule", "BC-BR-653"), Trait("Rule", "BC-BR-654"), Trait("Rule", "BC-BR-656")]
    public async Task PinUpdateAndDelete_NeedTheVersion_UpdateKeepsThePin_AndDeletingANoticeDeletesItsComments()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<INoticeRepository>();
        var (company, a, b) = await SeedAsync(uow);

        var id = await repository.InsertAsync(new NoticeContent("T", "B"), a, "a", company, uow.Transaction, None);
        var commentId = await repository.InsertCommentAsync(id, "c", b, "b", company, uow.Transaction, None);
        var stalePin = await repository.UpdatePinAsync(id, true, 2, "admin", company, uow.Transaction, None);
        var pinned = await repository.UpdatePinAsync(id, true, 1, "admin", company, uow.Transaction, None);
        var stale = await repository.UpdateAsync(id, new("T2", "B2"), 1, "a", company, uow.Transaction, None);
        var updated = await repository.UpdateAsync(id, new("T2", "B2"), 2, "a2", company, uow.Transaction, None);
        var notice = await repository.FindAsync(id, true, company, uow.Transaction, None);
        var commentStale = await repository.UpdateCommentAsync(commentId, "x", 5, "b", company, uow.Transaction, None);
        var commentUpdated = await repository.UpdateCommentAsync(commentId, "c2", 1, "b2", company, uow.Transaction, None);
        var comments = await repository.ListCommentsAsync(id, company, uow.Transaction, None);
        var staleDelete = await repository.DeleteAsync(id, 2, company, uow.Transaction, None);
        var deleted = await repository.DeleteAsync(id, 3, company, uow.Transaction, None);
        var left = await uow.Transaction.Connection!.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM bc_notice_comment WHERE company_id = @Company AND id = @Id", new { Company = company, Id = commentId }, uow.Transaction);

        (stalePin, pinned, stale, updated).Should().Be((false, true, false, true));
        (commentStale, commentUpdated, staleDelete, deleted).Should().Be((false, true, false, true));
        notice.Should().BeEquivalentTo(new { Title = "T2", Body = "B2", Pinned = true, Version = 3, AuthorUserId = a, AuthorName = "Notice A", UpdatedBy = "a2" });
        comments.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { Id = commentId, NoticeId = id, Body = "c2", Version = 2, AuthorUserId = b, AuthorName = "it-notice-b", UpdatedBy = "b2" });
        left.Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "BC-UT-655"), Trait("Rule", "BC-BR-651"), Trait("Rule", "BC-BR-655")]
    public async Task Comment_OfAnotherCompany_IsNotFound_NorChanged()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<INoticeRepository>();
        var (company, a, _) = await SeedAsync(uow);
        var other = await uow.Transaction.Connection!.ExecuteScalarAsync<long>(OtherCompany, transaction: uow.Transaction);
        var id = await repository.InsertAsync(new("T", "B"), a, "a", company, uow.Transaction, None);
        var commentId = await repository.InsertCommentAsync(id, "c", a, "a", company, uow.Transaction, None);

        (await repository.FindCommentAsync(commentId, false, other, uow.Transaction, None)).Should().BeNull();
        (await repository.UpdateCommentAsync(commentId, "x", 1, "o", other, uow.Transaction, None)).Should().BeFalse();
        (await repository.DeleteCommentAsync(commentId, 1, other, uow.Transaction, None)).Should().BeFalse();
        (await repository.DeleteAsync(id, 1, other, uow.Transaction, None)).Should().BeFalse();
        (await repository.FindCommentAsync(commentId, false, company, uow.Transaction, None))!.Body.Should().Be("c");
    }

    private async Task<(long Company, long A, long B)> SeedAsync(IUnitOfWork uow)
    {
        var connection = uow.Transaction.Connection!;
        var company = db.Company.CompanyId;
        await connection.ExecuteAsync(Seed, new { Company = company }, uow.Transaction);
        var a = await connection.ExecuteScalarAsync<long>("SELECT id FROM sys_app_user WHERE userid = 'it-notice-a'", transaction: uow.Transaction);
        var b = await connection.ExecuteScalarAsync<long>("SELECT id FROM sys_app_user WHERE userid = 'it-notice-b'", transaction: uow.Transaction);
        return (company, a, b);
    }
}
