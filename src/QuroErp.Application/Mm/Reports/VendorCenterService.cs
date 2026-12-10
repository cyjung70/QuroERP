using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Application.Mm.Reports;

/// <summary>
/// The vendors of the vendor center: NamePrefix is the start of the vendor name in upper case (any case matches), Valid the use
/// flag Y or N, or null for every vendor.
/// </summary>
public sealed record VendorCenterFilter(string? NamePrefix, string? Valid);

/// <summary>Reads of the vendor center (MM-UC-026). Every read is the signed-in company's.</summary>
public interface IVendorCenterRepository
{
    /// <summary>The vendors of the filter (MM-BR-977).</summary>
    Task<IReadOnlyList<VendorCenterVendor>> FindVendorsAsync(
        VendorCenterFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The supplier invoices and Debit Memos with a balance, not void, of the vendors of the filter (MM-BR-971).</summary>
    Task<IReadOnlyList<VendorCenterInvoice>> FindInvoicesAsync(
        VendorCenterFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Vendor center (MM-UC-026): every vendor of the conditions with its current amount due per document currency, by vendor name
/// (MM-BR-977, MM-BR-971). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class VendorCenterService(
    IVendorCenterRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<IReadOnlyList<VendorCenterRowDto>> RowsAsync(VendorCenterQuery query, CancellationToken cancellationToken)
    {
        var filter = FilterOf(query);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var vendors = await repository.FindVendorsAsync(filter, companyId, tx, cancellationToken);
        var invoices = vendors.Count == 0 ? [] : await repository.FindInvoicesAsync(filter, companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // A vendor without a currency buys in the company's base currency (BC-BR-415), USD without a company
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        return [.. VendorCenterReport.Rows(vendors, invoices, baseCurrency).Select(r => new VendorCenterRowDto(r.VendorId, r.VName, r.CurrencyCode, r.AmtDue))];
    }

    /// <summary>The name start in upper case (vendor names are upper case) and the use flag Y or N, or null for every vendor.</summary>
    public static VendorCenterFilter FilterOf(VendorCenterQuery query) =>
        new(string.IsNullOrWhiteSpace(query.VendorName) ? null : query.VendorName.Trim().ToUpperInvariant(), ValidOf(query.ValidFlag));

    /// <summary>Y or N from the use flag condition, null for any other value (DISPLAY_OPTIONS ALL).</summary>
    public static string? ValidOf(string? validFlag) => validFlag?.Trim().ToUpperInvariant() is "Y" or "N" ? validFlag.Trim().ToUpperInvariant() : null;
}
