using System.Data;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.Users;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Common.Auth;

/// <summary>
/// Two companies in one database: the same user ID may exist in both, a user is found only through its own company, and
/// auto-login tokens, login logs, password history and user management stay inside the company (TASK-CORE-092, BC-BR-017,
/// database.md "회사 키"). Every test rolls back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class LoginCompanyIsolationTests(AuthSchemaFixture db)
{
    private const string UserId = "iso_kim";

    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly DateTimeOffset Now = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    [DatabaseFact, Trait("Id", "CORE-092-IT-01"), Trait("Rule", "BC-BR-017")]
    public async Task SameUserId_InBothCompanies_IsFoundOnlyThroughItsOwnCompanyCode()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (main, kr) = await TwoCompaniesAsync(tx);
        var mainUser = await InsertUserAsync(tx, main);
        var krUser = await InsertUserAsync(tx, kr);
        var users = db.Get<IAppUserRepository>();
        var mainCode = await tx.Connection!.QuerySingleAsync<string>("SELECT company_code FROM bc_company WHERE id = @main", new { main }, tx);

        (await users.FindCompanyByCodeAsync("ISO-KR", tx, None)).Should().Be(new LoginCompany(kr, "ISO-KR", "Isolation KR"));
        (await users.FindCompanyByCodeAsync("NOPE", tx, None)).Should().BeNull();
        (await users.LockByUserIdAsync(UserId, kr, tx, None))!.Id.Should().Be(krUser);
        (await users.FindByUserIdAsync(UserId, main, tx, None))!.Id.Should().Be(mainUser);
        (await users.FindByIdAsync(krUser, kr, tx, None))!.CompanyCode.Should().Be("ISO-KR");
        (await users.FindByIdAsync(mainUser, main, tx, None))!.CompanyCode.Should().Be(mainCode);
        (await users.FindByIdAsync(krUser, main, tx, None)).Should().BeNull();
        (await users.LockByIdAsync(mainUser, kr, tx, None)).Should().BeNull();

        (await RefusedAsync(tx, () => InsertUserAsync(tx, kr))).Should().Be("uq_sys_app_user_company_id_userid");
    }

    [DatabaseFact, Trait("Id", "CORE-092-IT-02")]
    public async Task TokensLogsAndPasswordHistory_StayWithTheCompany()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (main, kr) = await TwoCompaniesAsync(tx);
        var krUser = await InsertUserAsync(tx, kr);
        var tokens = db.Get<IAutoLoginTokenRepository>();
        var history = db.Get<IPasswordHistoryRepository>();

        await tokens.InsertAsync(krUser, "iso-token", Now.AddDays(14), null, Now, kr, tx, None);
        (await tokens.FindByHashAsync("iso-token", false, tx, None))!.CompanyId.Should().Be(kr);
        await tokens.RevokeAsync(krUser, "iso-token", Now, main, tx, None);
        await tokens.RevokeAllAsync(krUser, Now, main, tx, None);
        (await tokens.FindByHashAsync("iso-token", false, tx, None))!.RevokedAt.Should().BeNull("another company cannot revoke it");
        await tokens.RevokeAsync(krUser, "iso-token", Now, kr, tx, None);
        (await tokens.FindByHashAsync("iso-token", false, tx, None))!.RevokedAt.Should().NotBeNull();

        await db.Get<IUserLoginLogRepository>().InsertAsync(
            new UserLoginLog(Now, krUser, UserId, "127.0.0.1", true, LoginEvents.LoginOk, null, null), kr, tx, None);
        (await tx.Connection!.QuerySingleAsync<long>(
            "SELECT company_id FROM sys_user_login_log WHERE app_user_id = @krUser", new { krUser }, tx)).Should().Be(kr);

        await history.InsertAsync(krUser, "hash-1", "t", kr, tx, None);
        (await history.FindRecentAsync(krUser, 3, kr, tx, None)).Should().Equal("hash-1");
        (await history.FindRecentAsync(krUser, 3, main, tx, None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "CORE-092-IT-03")]
    public async Task UserManagement_CannotReadOrChangeTheOtherCompanysUser()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (main, kr) = await TwoCompaniesAsync(tx);
        var mainUser = await InsertUserAsync(tx, main);
        var krUser = await InsertUserAsync(tx, kr);
        var users = db.Get<IUserRepository>();
        var krRow = (await users.FindAsync(krUser, false, kr, tx, None))!;

        (await users.FindAsync(krUser, false, main, tx, None)).Should().BeNull();
        (await users.FindPasswordHashAsync(krUser, main, tx, None)).Should().BeNull();
        (await users.SearchAsync(new UserSearch(UserId, null, null, null, 0, 10), kr, tx, None)).Users.Select(u => u.Id).Should().Equal(krUser);
        (await users.UserIdExistsAsync(UserId, kr, tx, None)).Should().BeTrue();

        await users.ResetPasswordAsync(krUser, "changed", Now, "t", main, tx, None);
        await users.RaiseTokenVersionAsync(krUser, main, tx, None);
        (await tx.Connection!.QuerySingleAsync<(string Hash, int Version)>(
            "SELECT password_hash, token_version FROM sys_app_user WHERE id = @krUser", new { krUser }, tx))
            .Should().Be(("hash", 0), "another company's reset and sign-out change nothing");
        (await users.FindAsync(mainUser, false, main, tx, None)).Should().NotBeNull();
        krRow.Id.Should().Be(krUser);
    }

    // The fixture company and a second one; the transaction rolls both back
    private async Task<(long Main, long Kr)> TwoCompaniesAsync(IDbTransaction tx)
    {
        var kr = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('ISO-KR', 'Isolation KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);
        return (db.Company.CompanyId, kr);
    }

    private static Task<long> InsertUserAsync(IDbTransaction tx, long companyId) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sys_app_user (company_id, userid, password_hash, valid_flag, created_by, updated_by)
            VALUES (@companyId, @UserId, 'hash', 'Y', 't', 't') RETURNING id
            """,
            new { companyId, UserId }, tx);

    // Runs a write that a unique key refuses inside a savepoint, so the test transaction goes on
    private static async Task<string?> RefusedAsync(IDbTransaction tx, Func<Task> write)
    {
        await tx.Connection!.ExecuteAsync("SAVEPOINT refused", transaction: tx);
        try
        {
            await write();
            return null;
        }
        catch (PostgresException e)
        {
            return e.ConstraintName;
        }
        finally
        {
            await tx.Connection!.ExecuteAsync("ROLLBACK TO SAVEPOINT refused", transaction: tx);
        }
    }
}
