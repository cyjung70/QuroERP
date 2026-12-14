using System.Data;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Domain.Bc.Companies;
using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Application.Bc.Companies;

/// <summary>A new company row (bc_company) with its country values (BC-BR-301, BC-BR-313).</summary>
public sealed record NewCompanyRow(
    string CompanyCode, string Name, string CountryCode, string BaseCurrencyCode, string DefaultLangCode, string TimeZone,
    string DateFormat = "MM/dd/yyyy");

/// <summary>
/// Makes a company with its basic data (TASK-CORE-090). The basic data comes from the database functions the install command uses
/// too (Schema 0431), so the Seed and every company's basic data have one source.
/// </summary>
public interface ICompanyBasicDataRepository
{
    /// <summary>Company creations wait for each other until the transaction ends.</summary>
    Task LockAsync(IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Every company in code order. bc_company is shared, so this reads all companies by design (TASK-CORE-101).</summary>
    Task<IReadOnlyList<CompanySummaryDto>> FindAllAsync(IDbTransaction transaction, CancellationToken cancellationToken);

    Task<bool> CodeExistsAsync(string companyCode, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Every company with whether it is in use and has a system admin, the company rows locked until the transaction ends, so two
    /// deactivations cannot leave no active company with a system admin (BC-BR-323). bc_company is shared.
    /// </summary>
    Task<IReadOnlyList<CompanyState>> LockStatesAsync(IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Puts the company in use or out of use. Its data stays (BC-BR-323).</summary>
    Task SetActiveAsync(long companyId, bool active, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Raises the token version of every user of the company, so their tokens no longer refresh (BC-BR-323).</summary>
    Task RaiseTokenVersionsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new company id.</returns>
    Task<long> InsertCompanyAsync(NewCompanyRow company, string createdBy, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The default business place, warehouses with their system locations, inventory setting, NONE tax code and the first company's
    /// Seed rows (codes, roles, menus, role menus, label formats), then the country tax codes (BC-BR-505) and module decimals
    /// (BC-BR-422).
    /// </summary>
    Task CreateBasicDataAsync(
        string countryCode, IReadOnlyList<DecimalSetting> decimals, string createdBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>An account with the company's admin role that must change its password at first sign-in.</summary>
    /// <returns>The new user id, or null when the company has no admin role.</returns>
    Task<long?> InsertAdminAsync(
        string userId, string passwordHash, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
