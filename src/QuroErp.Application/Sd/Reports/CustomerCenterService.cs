using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>
/// The customers of the customer center: NamePrefix is the start of the customer name in upper case (any case matches), Phone a
/// part of phone 1, 2 or 3 and Address a part of address 1 or 2 (any case), Valid the use flag Y or N or null for every customer,
/// Rows the most customers.
/// </summary>
public sealed record CustomerCenterFilter(string? NamePrefix, string? Phone, string? Address, string? Valid, int Rows);

/// <summary>Reads of the customer center (SD-UC-046). Every read is the signed-in company's.</summary>
public interface ICustomerCenterRepository
{
    /// <summary>The first Rows customers of the filter by customer name (SD-BR-812).</summary>
    Task<IReadOnlyList<CustomerCenterCustomer>> FindCustomersAsync(
        CustomerCenterFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The invoices and Credit Memos with a balance, not void, of these customers (SD-BR-308).</summary>
    Task<IReadOnlyList<CustomerCenterInvoice>> FindInvoicesAsync(
        IReadOnlyCollection<long> customerIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Customer center (SD-UC-046): the customers of the conditions with their contacts and current AR balance, by customer name
/// (SD-BR-812, SD-BR-308). Read only. The screen, the PDF and the sheet use these rows.
/// </summary>
public sealed class CustomerCenterService(
    ICustomerCenterRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<IReadOnlyList<CustomerCenterRowDto>> RowsAsync(CustomerCenterQuery query, CancellationToken cancellationToken)
    {
        var filter = FilterOf(query);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var customers = await repository.FindCustomersAsync(filter, companyId, tx, cancellationToken);
        var invoices = customers.Count == 0
            ? []
            : await repository.FindInvoicesAsync([.. customers.Select(c => c.CustomerId)], companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // A customer without a currency sells in the company's base currency (BC-BR-415), USD without a company
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        return [.. CustomerCenterReport.Rows(customers, invoices, baseCurrency, filter.Rows).Select(ToDto)];
    }

    /// <summary>The conditions: the name start in upper case (customer names are upper case), the phone and address parts trimmed,
    /// the use flag Y or N or null for every customer, and the row limit (200 by default).</summary>
    public static CustomerCenterFilter FilterOf(CustomerCenterQuery query) => new(
        string.IsNullOrWhiteSpace(query.CustomerName) ? null : query.CustomerName.Trim().ToUpperInvariant(),
        string.IsNullOrWhiteSpace(query.Phone) ? null : query.Phone.Trim(),
        string.IsNullOrWhiteSpace(query.Address) ? null : query.Address.Trim(),
        ValidOf(query.ValidFlag),
        CustomerCenterReport.RowsOf(query.Rows));

    /// <summary>Y or N from the use flag condition, null for any other value (DISPLAY_OPTIONS ALL).</summary>
    public static string? ValidOf(string? validFlag) =>
        validFlag?.Trim().ToUpperInvariant() is "Y" or "N" ? validFlag.Trim().ToUpperInvariant() : null;

    private static CustomerCenterRowDto ToDto(CustomerCenterRow r)
    {
        var c = r.Customer;
        return new(c.CustomerId, c.CName, r.CurrencyCode, r.AmtDue, c.Phone1, c.Phone2, c.Rep, r.Address, c.City, c.State, c.ZipCode,
            c.FaxNo, c.Contact);
    }
}
