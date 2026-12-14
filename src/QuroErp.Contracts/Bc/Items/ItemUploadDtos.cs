namespace QuroErp.Contracts.Bc.Items;

/// <summary>Item upload API routes (BC-UC-025). Uploads are multipart/form-data with the CSV in field <see cref="FormField"/>.</summary>
public static class ItemUploadRoutes
{
    /// <summary>POST saves the file's items (MM-BR-828).</summary>
    public const string Base = ItemRoutes.Base + "/uploads";

    /// <summary>GET {Base}/template.csv: the heading-only CSV file (MM-BR-826).</summary>
    public const string Template = "template.csv";

    /// <summary>POST {Base}/validate: checks only, saves nothing (MM-BR-828).</summary>
    public const string Validate = "validate";

    public const string FormField = "file";

    /// <summary>File size limit (MM-BR-826). The API checks it again.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;
}

/// <summary>One row that cannot be registered. Row is the data row number (heading excluded, from 1); Reason is a message code.</summary>
public sealed record ItemUploadErrorDto(int Row, string? Column, string? Value, string Reason);

/// <summary>
/// The check result (MM-BR-828): the number of data rows and the error rows in row order. Code is MM-E-828 when there are error
/// rows, else null; then saving registers every row.
/// </summary>
public sealed record ItemUploadCheckDto(int RowCount, IReadOnlyList<ItemUploadErrorDto> Errors, string? Code);

/// <summary>The number of items registered in one transaction (MM-BR-828).</summary>
public sealed record ItemUploadResultDto(int CreatedCount);
