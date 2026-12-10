namespace QuroErp.Contracts.Mm.Vendors;

/// <summary>Vendor upload API routes (MM-UC-028, api.md "파일 올리기 (CSV)").</summary>
public static class VendorUploadRoutes
{
    /// <summary>POST: check again and save every row in one transaction (MM-BR-862).</summary>
    public const string Base = VendorRoutes.Base + "/uploads";

    /// <summary>GET {Base}/template.csv: the empty CSV with the header line only (MM-BR-860).</summary>
    public const string Template = "template.csv";

    /// <summary>POST {Base}/validate: check only, nothing is saved (MM-BR-862).</summary>
    public const string Validate = "validate";

    /// <summary>The multipart form field that carries the CSV file.</summary>
    public const string FileFormField = "file";

    /// <summary>Largest file: 2 MB (MM-BR-860).</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>Most data rows in one file (MM-BR-860).</summary>
    public const int MaxRows = 5000;
}

/// <summary>
/// A row that cannot be saved. Row is the data row number (header and blank lines not counted, from 1). Column is the vendor
/// property name of the cell, Value its text in the file; both are null when the error is not about one cell. Reason is the
/// message code (e.g. MM-E-851, MM-E-852, Common-E-002) and Args its arguments.
/// </summary>
public sealed record VendorUploadErrorDto(int Row, string? Column, string? Value, string Reason, IReadOnlyList<string> Args);

/// <summary>
/// The check of a file: the number of data rows and the rows with errors. Code is MM-E-862 when there is an error row, else null;
/// the file can be saved only when Errors is empty.
/// </summary>
public sealed record VendorUploadCheckDto(int RowCount, IReadOnlyList<VendorUploadErrorDto> Errors, string? Code);

/// <summary>The number of vendors the save created.</summary>
public sealed record VendorUploadResultDto(int CreatedCount);
