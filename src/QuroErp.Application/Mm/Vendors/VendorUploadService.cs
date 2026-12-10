using System.Data;
using System.Globalization;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Vendors;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Codes;
using QuroErp.Domain.Mm.Vendors;

namespace QuroErp.Application.Mm.Vendors;

/// <summary>
/// The save of an upload: the created count, or the error rows when nothing was saved (the API answers 400 MM-E-862 then).
/// </summary>
public sealed record VendorUploadOutcome(VendorUploadResultDto? Result, VendorUploadCheckDto? Rejected);

/// <summary>
/// Vendor upload (MM-UC-028): rows of a CSV file get the same checks, defaults and normalization as a new vendor on the vendor
/// screen (MM-BR-861) and are saved all together or not at all (MM-BR-862).
/// </summary>
public sealed class VendorUploadService(
    IVendorRepository vendors, ILocalizationRepository localization, ITaxCodeRepository taxCodes, ICodeValidator codes,
    IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    // MM-BR-855: the code columns and their Major codes
    private static readonly (string Column, string Major)[] CodeColumns =
    [
        (nameof(VendorFields.Terms), CodeMajors.Terms),
        (nameof(VendorFields.ValidFlag), CodeMajors.ValidFlag),
        (nameof(VendorFields.State), CodeMajors.State),
        (nameof(VendorFields.ShipState), CodeMajors.State),
    ];

    /// <summary>The empty CSV: a byte order mark and the header line (MM-BR-860).</summary>
    public static byte[] Template() => VendorUpload.Template();

    /// <summary>Checks the file and saves nothing (MM-BR-862).</summary>
    /// <exception cref="BadRequestException">MM-E-860 when the file cannot be read (MM-BR-860).</exception>
    public async Task<VendorUploadCheckDto> ValidateAsync(Stream? content, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(content, cancellationToken);
        var invalidCodes = await InvalidCodesAsync(rows, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var (_, errors) = await CheckAsync(rows, invalidCodes, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return ToCheck(rows.Count, errors);
    }

    /// <summary>
    /// Checks the file again and, only when no row has an error, creates every vendor in one transaction (MM-BR-862).
    /// </summary>
    /// <exception cref="BadRequestException">MM-E-860 when the file cannot be read (MM-BR-860).</exception>
    public async Task<VendorUploadOutcome> SaveAsync(Stream? content, string createdBy, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(content, cancellationToken);
        var invalidCodes = await InvalidCodesAsync(rows, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var (valid, errors) = await CheckAsync(rows, invalidCodes, uow.Transaction, cancellationToken);
        if (errors.Count > 0)
        {
            return new VendorUploadOutcome(null, ToCheck(rows.Count, errors));
        }
        foreach (var vendor in valid)
        {
            await vendors.InsertAsync(vendor, createdBy, companyContext.CompanyId, uow.Transaction, cancellationToken);
        }
        await uow.CommitAsync(cancellationToken);
        return new VendorUploadOutcome(new VendorUploadResultDto(valid.Count), null);
    }

    // MM-BR-860: the size is checked while reading so a large body is not held whole
    private static async Task<IReadOnlyList<VendorUploadRow>> ReadAsync(Stream? content, CancellationToken cancellationToken)
    {
        if (content is null)
        {
            throw new BadRequestException(VendorUpload.FileErrorCode, VendorUpload.FileProblem.Empty);
        }
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > VendorUpload.MaxBytes)
            {
                throw new BadRequestException(VendorUpload.FileErrorCode, VendorUpload.FileProblem.TooLarge, VendorUpload.MaxBytes);
            }
        }
        try
        {
            return VendorUpload.Parse(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        }
        catch (DomainException e) when (e.Code == VendorUpload.FileErrorCode)
        {
            throw new BadRequestException(e.Code, [.. e.Args]);
        }
    }

    // MM-BR-855: each distinct code value is checked once; the result is the (Major, value) pairs that are not valid
    private async Task<HashSet<(string Major, string Value)>> InvalidCodesAsync(
        IReadOnlyList<VendorUploadRow> rows, CancellationToken cancellationToken)
    {
        var invalid = new HashSet<(string, string)>();
        var values = rows
            .SelectMany(r => CodeColumns.Select(c => (c.Major, Value: Blank(r.ValueOf(c.Column)))))
            .Where(p => p.Value is not null)
            .Select(p => (p.Major, Value: p.Value!))
            .Distinct();
        foreach (var (major, value) in values)
        {
            try
            {
                await codes.EnsureValidAsync(major, value, cancellationToken);
            }
            catch (DomainException)
            {
                invalid.Add((major, value));
            }
        }
        return invalid;
    }

    // MM-BR-861: the first error of each row, in the order the vendor screen checks a new vendor
    private async Task<(List<Vendor> Valid, List<VendorUploadError> Errors)> CheckAsync(
        IReadOnlyList<VendorUploadRow> rows, HashSet<(string Major, string Value)> invalidCodes, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var country = (await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken))?.CountryCode
            ?? CountryProfiles.Us;
        var errors = new Dictionary<int, VendorUploadError>();
        var created = new Dictionary<int, Vendor>();
        foreach (var row in rows)
        {
            var code = CodeColumns.FirstOrDefault(c => Blank(row.ValueOf(c.Column)) is { } v && invalidCodes.Contains((c.Major, v)));
            if (code.Column is not null)
            {
                errors[row.Row] = VendorUpload.Error(row, code.Column, CodeMessages.InvalidCode, code.Major, Blank(row.ValueOf(code.Column))!);
                continue;
            }
            var (vendor, error) = VendorUpload.Check(row, country == CountryProfiles.Kr);
            if (error is not null)
            {
                errors[row.Row] = error;
            }
            else
            {
                created[row.Row] = vendor!;
            }
        }

        // MM-BR-861: a name an earlier row has, or a vendor already has
        foreach (var duplicate in VendorUpload.FindDuplicateNames(rows.Where(r => created.ContainsKey(r.Row))))
        {
            errors[duplicate.Row] = duplicate;
            created.Remove(duplicate.Row);
        }
        var existing = await vendors.FindExistingNamesAsync(
            created.Values.Select(v => v.VName).ToList(), companyContext.CompanyId, transaction, cancellationToken);
        foreach (var row in rows.Where(r => created.TryGetValue(r.Row, out var v) && existing.Contains(v.VName)))
        {
            errors[row.Row] = VendorUpload.Error(row, nameof(Vendor.VName), Vendor.DuplicateNameCode, created[row.Row].VName);
            created.Remove(row.Row);
        }

        // BC-BR-415, BC-BR-523
        var currencies = (await localization.FindCurrenciesAsync(transaction, cancellationToken))
            .Where(c => c.UseYn).Select(c => c.CurrencyCode).ToHashSet(StringComparer.Ordinal);
        var usableTaxCodes = (await taxCodes.FindAllAsync(forUpdate: false, companyContext.CompanyId, transaction, cancellationToken))
            .Where(t => t.UseYn).ToList();
        var defaultTaxCodeId = usableTaxCodes.FirstOrDefault(t => t.TaxCode == Vendor.DefaultTaxCode(country))?.Id;
        var valid = new List<Vendor>(created.Count);
        foreach (var row in rows.Where(r => created.ContainsKey(r.Row)))
        {
            var fields = created[row.Row].Fields;
            if (fields.CurrencyCode is { } currency && !currencies.Contains(currency))
            {
                errors[row.Row] = VendorUpload.Error(row, nameof(VendorFields.CurrencyCode), Vendor.CurrencyCode, currency);
            }
            else if (fields.TaxCodeId is { } taxCodeId && !usableTaxCodes.Any(t => t.Id == taxCodeId))
            {
                errors[row.Row] = VendorUpload.Error(row, nameof(VendorFields.TaxCodeId), Vendor.TaxCodeCode, taxCodeId);
            }
            else
            {
                valid.Add(Vendor.Restore(0, created[row.Row].VName, fields with { TaxCodeId = fields.TaxCodeId ?? defaultTaxCodeId }));
            }
        }
        return (valid, errors.Values.OrderBy(e => e.Row).ToList());
    }

    private static VendorUploadCheckDto ToCheck(int rowCount, List<VendorUploadError> errors) => new(
        rowCount,
        errors.Select(e => new VendorUploadErrorDto(
            e.Row, e.Column, e.Value, e.Reason, e.Args.Select(a => Convert.ToString(a, CultureInfo.InvariantCulture) ?? "").ToList())).ToList(),
        errors.Count == 0 ? null : VendorUpload.RowErrorsCode);

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
