using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>
/// The customers of the customer list: NamePrefix is the start of the customer name in upper case (any case matches), Valid the use
/// flag Y or N or null for every customer, Rows the most customers.
/// </summary>
public sealed record CustomerListFilter(string? NamePrefix, string? Valid, int Rows);

/// <summary>Reads of the customer list (SD-UC-047). Every read is the signed-in company's.</summary>
public interface ICustomerListRepository
{
    /// <summary>The first Rows customers of the filter by customer name (SD-BR-813).</summary>
    Task<IReadOnlyList<CustomerListCustomer>> FindCustomersAsync(
        CustomerListFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The invoices and Credit Memos with a balance, not void, of these customers (SD-BR-308).</summary>
    Task<IReadOnlyList<CustomerListInvoice>> FindInvoicesAsync(
        IReadOnlyCollection<long> customerIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Customer list (SD-UC-047): the customers of the conditions with their contacts, address and current AR balance, by customer name
/// (SD-BR-813, SD-BR-308). Read only. The screen, the PDF and the sheet use these rows.
/// </summary>
public sealed class CustomerListService(
    ICustomerListRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<IReadOnlyList<CustomerListRowDto>> RowsAsync(CustomerListQuery query, CancellationToken cancellationToken)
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
        return [.. CustomerListReport.Rows(customers, invoices, baseCurrency, filter.Rows).Select(ToDto)];
    }

    /// <summary>The conditions: the name start in upper case (customer names are upper case), the use flag Y or N or null for every
    /// customer, and the row limit (200 by default).</summary>
    public static CustomerListFilter FilterOf(CustomerListQuery query) => new(
        string.IsNullOrWhiteSpace(query.CustomerName) ? null : query.CustomerName.Trim().ToUpperInvariant(),
        ValidOf(query.ValidFlag),
        CustomerListReport.RowsOf(query.Rows));

    /// <summary>Y or N from the use flag condition, null for any other value (DISPLAY_OPTIONS ALL).</summary>
    public static string? ValidOf(string? validFlag) =>
        validFlag?.Trim().ToUpperInvariant() is "Y" or "N" ? validFlag.Trim().ToUpperInvariant() : null;

    private static CustomerListRowDto ToDto(CustomerListRow r)
    {
        var c = r.Customer;
        return new(c.CustomerId, c.CName, r.CurrencyCode, r.AmtDue, c.Contact, c.Phone1, c.Phone2, c.FaxNo, c.Addr1, c.Addr2, c.City,
            c.State, c.ZipCode, c.Rep);
    }
}
