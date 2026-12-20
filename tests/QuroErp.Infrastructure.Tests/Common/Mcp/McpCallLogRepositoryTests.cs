using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Mcp;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Common.Mcp;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Common.Mcp;

/// <summary>
/// sys_mcp_call_log on real PostgreSQL (TASK-CORE-145, BC-BR-697): one row per call in the caller's company, client_type AI,
/// the result code NULL for a success, and no row in another company. Every test rolls back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class McpCallLogRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    [DatabaseFact, Trait("Id", "BC-UT-697"), Trait("Rule", "BC-BR-697")]
    public async Task SuccessAndToolError_AreOneRowEach_InTheCallersCompanyOnly()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (main, other) = await TwoCompaniesAsync(tx);
        var user = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sys_app_user (company_id, userid, password_hash, valid_flag, created_by, updated_by)
            VALUES (@main, 'mcp_log_kim', 'hash', 'Y', 't', 't') RETURNING id
            """, new { main }, tx);
        var repository = db.Get<IMcpCallLogRepository>();

        await repository.InsertAsync(
            new McpCallLog(user, null, "item_search", Editions.Community, LicenseStates.None, 3, true, 42, null), main, tx, None);
        await repository.InsertAsync(
            new McpCallLog(user, null, "purchase_order_status", Editions.Community, LicenseStates.None, 0, false, 7, "Common-E-007"),
            main, tx, None);

        var rows = (await tx.Connection!.QueryAsync<Row>(
            """
            SELECT company_id, app_user_id, api_client_id, tool_name, client_type, edition, license_state, row_count, truncated,
                   duration_ms, result_code
            FROM sys_mcp_call_log WHERE app_user_id = @user ORDER BY id
            """, new { user }, tx)).ToList();
        rows.Should().BeEquivalentTo(
            [
                new Row(main, user, null, "item_search", ClientTypes.Ai, Editions.Community, LicenseStates.None, 3, true, 42, null),
                new Row(main, user, null, "purchase_order_status", ClientTypes.Ai, Editions.Community, LicenseStates.None, 0, false, 7,
                    "Common-E-007"),
            ],
            o => o.WithStrictOrdering());
        (await tx.Connection!.QuerySingleAsync<long>(
            "SELECT count(*) FROM sys_mcp_call_log WHERE company_id = @other", new { other }, tx)).Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "BC-UT-697"), Trait("Rule", "BC-BR-697")]
    public async Task ApiKeyCaller_KeepsTheKey_NotAUser()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var main = db.Company.CompanyId;
        var role = await tx.Connection!.QuerySingleAsync<long>(
            "SELECT id FROM sys_role WHERE company_id = @main ORDER BY id LIMIT 1", new { main }, tx);
        var key = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sys_api_client (company_id, client_code, key_hash, role_id, created_by, updated_by)
            VALUES (@main, 'mcp-log-key', 'mcp-log-hash', @role, 't', 't') RETURNING id
            """, new { main, role }, tx);

        await db.Get<IMcpCallLogRepository>().InsertAsync(
            new McpCallLog(null, key, "stock_on_hand", Editions.Community, LicenseStates.None, 0, false, 3, ""), main, tx, None);

        var row = await tx.Connection!.QuerySingleAsync<(long? AppUserId, long? ApiClientId, string? ResultCode)>(
            "SELECT app_user_id, api_client_id, result_code FROM sys_mcp_call_log WHERE api_client_id = @key", new { key }, tx);
        row.Should().Be(((long?)null, (long?)key, (string?)null), "an empty result code is stored as NULL");
    }

    private sealed record Row(
        long CompanyId, long? AppUserId, long? ApiClientId, string ToolName, string ClientType, string Edition, string LicenseState,
        int RowCount, bool Truncated, int DurationMs, string? ResultCode);

    // The fixture company and a second one; the transaction rolls both back
    private async Task<(long Main, long Other)> TwoCompaniesAsync(IDbTransaction tx)
    {
        var other = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('MCP-LOG', 'MCP log other', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);
        return (db.Company.CompanyId, other);
    }
}
