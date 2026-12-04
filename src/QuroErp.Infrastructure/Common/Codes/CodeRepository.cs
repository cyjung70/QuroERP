using System.Data;
using Dapper;
using QuroErp.Application.Common.Codes;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Common.Codes;

/// <summary>Codes of one company (TASK-CORE-091): a code another company added or renamed is not seen.</summary>
internal sealed class CodeRepository : ICodeRepository
{
    private const string SelectActiveMajorExists = """
        SELECT EXISTS (SELECT 1 FROM sys_code_major WHERE company_id = @CompanyId AND major_code = @MajorCode AND use_yn)
        """;

    private const string SelectActiveMinors = """
        SELECT n.id, n.minor_code, n.sort_order
        FROM sys_code_minor n
        JOIN sys_code_major m ON m.id = n.major_id
        WHERE m.company_id = @CompanyId AND n.company_id = @CompanyId AND m.major_code = @MajorCode AND m.use_yn AND n.use_yn
        ORDER BY n.sort_order, n.minor_code
        """;

    private const string SelectActiveMinorExists = """
        SELECT EXISTS (
            SELECT 1
            FROM sys_code_minor n
            JOIN sys_code_major m ON m.id = n.major_id
            WHERE m.company_id = @CompanyId AND n.company_id = @CompanyId
              AND m.major_code = @MajorCode AND n.minor_code = @MinorCode AND m.use_yn AND n.use_yn)
        """;

    public async Task<IReadOnlyList<CodeMinorRow>?> FindActiveMinorsAsync(
        string majorCode, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        var majorExists = await connection.ExecuteScalarAsync<bool>(
            CompanySql.Command(SelectActiveMajorExists, companyId, new { MajorCode = majorCode }, transaction, cancellationToken));
        if (!majorExists)
        {
            return null;
        }
        var rows = await connection.QueryAsync<CodeMinorRow>(
            CompanySql.Command(SelectActiveMinors, companyId, new { MajorCode = majorCode }, transaction, cancellationToken));
        return rows.AsList();
    }

    public Task<bool> ExistsActiveAsync(
        string majorCode, string minorCode, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(CompanySql.Command(
            SelectActiveMinorExists, companyId, new { MajorCode = majorCode, MinorCode = minorCode }, transaction, cancellationToken));
}
