using System.Data;
using Dapper;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Common.DocumentNumbers;

/// <summary>One counter per (company, transaction type, period) (SD-BR-006, TASK-CORE-089).</summary>
internal sealed class DocumentNumberRepository : IDocumentNumberRepository
{
    private const string LockRow = """
        SELECT trans_no FROM sys_document_number
        WHERE company_id = @CompanyId AND trans_type = @TransType AND period = @Period
        FOR UPDATE
        """;

    // ON CONFLICT waits for a transaction inserting the same key and does nothing if that one commits
    private const string InsertRow = """
        INSERT INTO sys_document_number (company_id, trans_type, period, trans_no, created_by, updated_by)
        VALUES (@CompanyId, @TransType, @Period, @LastNo, @User, @User)
        ON CONFLICT (company_id, trans_type, period) DO NOTHING
        """;

    private const string Update = """
        UPDATE sys_document_number
        SET trans_no = @LastNo, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND trans_type = @TransType AND period = @Period
        """;

    public Task<string?> LockLastAsync(
        string transType, string period, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(CompanySql.Command(
            LockRow, companyId, new { TransType = transType, Period = period }, transaction, cancellationToken));

    public async Task<bool> TryCreateAsync(
        string transType, string period, string firstNo, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            InsertRow, companyId, new { TransType = transType, Period = period, LastNo = firstNo, User = user }, transaction,
            cancellationToken)) == 1;

    public Task SaveLastAsync(
        string transType, string period, string lastNo, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update, companyId, new { TransType = transType, Period = period, LastNo = lastNo, User = user }, transaction,
            cancellationToken));
}
