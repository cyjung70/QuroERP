using System.Data;
using Dapper;

namespace QuroErp.Infrastructure.Common.Persistence;

/// <summary>
/// Adds the company to a repository command (TASK-CORE-088, database.md "회사 키"). Repositories are Singletons, so the
/// company comes as a method argument: the Application service reads <c>ICompanyContext.CompanyId</c> and passes
/// <c>long companyId</c> right before the transaction.
/// <para>
/// Every SQL on a company table uses <c>@CompanyId</c>: <c>company_id = @CompanyId</c> in each SELECT, UPDATE and DELETE,
/// also when reading one row by id (another company's id is "not found"), and <c>company_id</c> = <c>@CompanyId</c> in each
/// INSERT. A company value from the request body, route or query is never used.
/// </para>
/// </summary>
public static class CompanySql
{
    /// <summary>The parameter name the SQL uses.</summary>
    public const string Parameter = "CompanyId";

    /// <summary>A command whose parameters are the properties of <paramref name="args"/> plus <c>@CompanyId</c>.</summary>
    public static CommandDefinition Command(
        string sql, long companyId, object? args, IDbTransaction transaction, CancellationToken cancellationToken) =>
        new(sql, Parameters(companyId, args), transaction, cancellationToken: cancellationToken);

    /// <summary>A command run once per row (Dapper runs a list of parameter sets row by row), each with <c>@CompanyId</c>.</summary>
    public static CommandDefinition CommandPerRow<T>(
        string sql, long companyId, IEnumerable<T> rows, IDbTransaction transaction, CancellationToken cancellationToken) =>
        new(sql, rows.Select(row => Parameters(companyId, row)).ToList(), transaction, cancellationToken: cancellationToken);

    /// <summary>The properties of <paramref name="args"/> (an object or <see cref="DynamicParameters"/>) plus <c>@CompanyId</c>.</summary>
    public static DynamicParameters Parameters(long companyId, object? args)
    {
        // A company id below 1 means the company context was never set; no row may be read or written with it
        ArgumentOutOfRangeException.ThrowIfLessThan(companyId, 1);
        var parameters = new DynamicParameters(args);
        parameters.Add(Parameter, companyId, DbType.Int64);
        return parameters;
    }
}
