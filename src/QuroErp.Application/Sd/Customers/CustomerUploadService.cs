using System.Data;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Codes;
using QuroErp.Domain.Sd.Customers;

namespace QuroErp.Application.Sd.Customers;

/// <summary>
/// Customer files (SD-UC-048, SD-BR-315~318, SD-BR-334): every row gets the checks, defaults and normalization of a new customer
/// on the customer screen (SD-BR-301~305, SD-BR-314, SD-BR-331, SD-BR-332, SD-BR-335, BC-BR-415, BC-BR-521~523). Rows only add
/// customers; a name already used, in the company or earlier in the file, is a wrong row. One wrong row and nothing is saved.
/// </summary>
public sealed class CustomerUploadService(
    ICustomerRepository customers, ICompanyRepository companies, ILocalizationRepository localization, ITaxCodeRepository taxCodes,
    ICodeRepository codes, IBusinessClock clock, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    // SD-BR-305: the code columns and their Major codes, as on the customer screen
    private static readonly (string Column, string Major)[] CodeColumns =
    [
        (CustomerUploadFile.Rep, CodeMajors.SalesRep),
        (CustomerUploadFile.Terms, CodeMajors.Terms),
        (CustomerUploadFile.FreightCharge, CodeMajors.FreightCharge),
        (CustomerUploadFile.DcStatus, CodeMajors.DiscountStatus),
        (CustomerUploadFile.ValidFlag, CodeMajors.ValidFlag),
        (CustomerUploadFile.State, CodeMajors.State),
        (CustomerUploadFile.ShipState, CodeMajors.State),
    ];

    /// <summary>The empty file (SD-BR-315).</summary>
    public static byte[] Template() => CustomerUploadFile.Template();

    /// <summary>Checks every row; nothing is saved (SD-BR-317).</summary>
    /// <exception cref="DomainException">SD-E-315 when the file itself is wrong; no row is checked then.</exception>
    public async Task<CustomerUploadCheckDto> ValidateAsync(byte[] content, CancellationToken cancellationToken)
    {
        var rows = CustomerUploadFile.Parse(content);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var (_, errors) = await CheckAsync(rows, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new CustomerUploadCheckDto(rows.Count, errors);
    }

    /// <summary>Checks the file again and saves all its rows in one transaction, or none (SD-BR-317).</summary>
    /// <exception cref="DomainException">SD-E-315 when the file itself is wrong.</exception>
    /// <exception cref="BadRequestException">SD-E-317 with the number of wrong rows; nothing is saved.</exception>
    public async Task<CustomerUploadResultDto> SaveAsync(byte[] content, string createdBy, CancellationToken cancellationToken)
    {
        var rows = CustomerUploadFile.Parse(content);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var (checkedRows, errors) = await CheckAsync(rows, tx, cancellationToken);
        if (errors.Count > 0)
        {
            throw new BadRequestException(CustomerUploadFile.ErrorRowsCode, errors.Select(e => e.Row).Distinct().Count());
        }
        foreach (var customer in checkedRows)
        {
            await customers.InsertAsync(customer, createdBy, companyContext.CompanyId, tx, cancellationToken);
        }
        await uow.CommitAsync(cancellationToken);
        return new CustomerUploadResultDto(checkedRows.Count);
    }

    private async Task<(List<Customer> Customers, List<CustomerUploadErrorDto> Errors)> CheckAsync(
        IReadOnlyList<CustomerUploadRow> rows, IDbTransaction tx, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var country = (await localization.FindCompanyAsync(companyId, tx, cancellationToken))?.CountryCode ?? CountryProfiles.Us;
        var billingFlow = Customer.BillingFlowOf((await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken))?.DefaultBillingFlow);
        var currencies = (await localization.FindCurrenciesAsync(tx, cancellationToken))
            .Where(c => c.UseYn).Select(c => c.CurrencyCode).ToHashSet(StringComparer.Ordinal);
        var allTaxCodes = await taxCodes.FindAllAsync(forUpdate: false, companyId, tx, cancellationToken);
        var defaultTaxCode = Customer.DefaultTaxCode(country) is { } defaultCode
            ? allTaxCodes.FirstOrDefault(t => t.TaxCode == defaultCode && t.UseYn)?.Id
            : null;
        var minors = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var major in CodeColumns.Select(c => c.Major).Distinct())
        {
            minors[major] = (await codes.FindActiveMinorsAsync(major, companyId, tx, cancellationToken) ?? [])
                .Select(m => m.MinorCode).ToHashSet(StringComparer.Ordinal);
        }
        var names = rows.Select(r => Customer.NormalizeName(r.Cell(CustomerUploadFile.CName))).OfType<string>().Distinct().ToList();
        var existing = (await customers.FindExistingNamesAsync(names, companyId, tx, cancellationToken)).ToHashSet(StringComparer.Ordinal);

        var today = clock.Today();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var created = new List<Customer>(rows.Count);
        var errors = new List<CustomerUploadError>();
        foreach (var row in rows)
        {
            var (values, rowErrors) = CustomerUploadFile.Read(row);
            if (values is null)
            {
                errors.AddRange(rowErrors);
                continue;
            }
            var found = new List<CustomerUploadError>();

            // SD-BR-305
            foreach (var (column, major) in CodeColumns)
            {
                if (row.Cell(column)?.Trim() is { } value && !minors[major].Contains(value))
                {
                    found.Add(new CustomerUploadError(row.RowNo, column, row.Cell(column), CodeMessages.InvalidCode, [major, value]));
                }
            }

            // BC-BR-415, BC-BR-523 (SD-BR-334)
            var fields = values.Fields;
            if (fields.CurrencyCode?.Trim().ToUpperInvariant() is { } currency && !currencies.Contains(currency))
            {
                found.Add(Refused(row, new DomainException(Customer.CurrencyCode, currency)));
            }
            if (values.TaxCode is { } taxCode)
            {
                var match = allTaxCodes.FirstOrDefault(t => t.TaxCode == taxCode && t.UseYn);
                if (match is null)
                {
                    found.Add(Refused(row, new DomainException(Customer.TaxCodeCode, taxCode)));
                }
                fields = fields with { TaxCodeId = match?.Id };
            }
            else if (fields.TaxCodeId is { } taxCodeId)
            {
                if (!allTaxCodes.Any(t => t.Id == taxCodeId && t.UseYn))
                {
                    found.Add(Refused(row, new DomainException(Customer.TaxCodeCode, taxCodeId)));
                }
            }
            else
            {
                fields = fields with { TaxCodeId = defaultTaxCode };
            }

            // SD-BR-301~304, 314, 331, 332, 335 and BC-BR-521, 522: the checks of a new customer on the screen
            Customer? customer = null;
            try
            {
                customer = Customer.Create(values.CName, fields, country, today, billingFlow);
            }
            catch (DomainException e)
            {
                // A tax code already reported is not reported again as missing
                if (!(e.Code == Customer.UsTaxCodeRequiredCode && found.Any(f => f.Reason == Customer.TaxCodeCode)))
                {
                    found.Add(Refused(row, e));
                }
            }

            // SD-BR-302, SD-BR-316: a new name only, once in the file
            if (Customer.NormalizeName(values.CName) is { } name)
            {
                if (existing.Contains(name) || !seen.Add(name))
                {
                    found.Add(Refused(row, new DomainException(Customer.DuplicateNameCode, name)));
                }
            }

            if (found.Count > 0 || customer is null)
            {
                errors.AddRange(found);
                continue;
            }
            created.Add(customer);
        }

        return (created, [.. errors.Select(e => new CustomerUploadErrorDto(e.RowNo, e.Column, e.Value, e.Reason, e.Args))]);
    }

    private static CustomerUploadError Refused(CustomerUploadRow row, DomainException exception) =>
        CustomerUploadFile.ErrorOf(row, exception);
}
