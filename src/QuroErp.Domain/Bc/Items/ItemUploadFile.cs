using System.Globalization;
using System.Text;
using QuroErp.Domain.Common;
using QuroErp.Validation;

namespace QuroErp.Domain.Bc.Items;

/// <summary>A row the upload cannot register (MM-BR-828): data row number, column, the value as read, and the reason message code.</summary>
/// <param name="Row">Data row number: the heading is row 0, so it is the file line number minus 1. Blank lines keep their number.</param>
/// <param name="Column">Column name as in <see cref="ItemUploadFile.Columns"/>; null when the whole row is wrong.</param>
public sealed record ItemUploadError(int Row, string? Column, string? Value, string Reason);

/// <summary>A row that passed the checks the file alone allows, as the new item it registers.</summary>
public sealed record ItemUploadRow(int Row, Item Item, IReadOnlyDictionary<string, string> Values);

/// <summary>The data rows of a file: the number read, the rows that passed, and one error for each row that did not.</summary>
public sealed record ItemUploadCheck(int RowCount, IReadOnlyList<ItemUploadRow> Rows, IReadOnlyList<ItemUploadError> Errors);

/// <summary>
/// Item upload files (MM-BR-826~828, BC-UC-025): UTF-8 CSV text. The first line is the heading; column names are item API property
/// names, case-insensitive, in any order. Blank lines are ignored. Each row is checked like a new item saved on the item screen
/// (MM-BR-827, Item.Create). Checks that need stored data (code values, used item codes and barcodes) are the caller's.
/// </summary>
public static class ItemUploadFile
{
    /// <summary>
    /// The file cannot be read: too large, too many rows, not UTF-8 CSV, or a heading with a missing, unknown or repeated column
    /// (MM-BR-826). Arg: the column, or the limit, that is wrong. Also the reason of a row whose number of values differs from the
    /// heading, or whose number or true/false value cannot be read.
    /// </summary>
    public const string FileCode = "MM-E-826";

    /// <summary>Some rows cannot be registered, so none is saved (MM-BR-828). Arg: number of error rows.</summary>
    public const string ErrorRowsCode = "MM-E-828";

    public const int MaxBytes = 2 * 1024 * 1024;
    public const int MaxRows = 5000;

    /// <summary>Every column a file may have, in template order. No stock quantity, moving average cost or item group (MM-BR-827).</summary>
    public static readonly IReadOnlyList<string> Columns =
    [
        "ItemCd", nameof(ItemFields.ItemName), nameof(ItemFields.ItemType), nameof(ItemFields.Unit), nameof(ItemFields.ItemClass),
        nameof(ItemFields.ItemName2), nameof(ItemFields.ItemDesc), nameof(ItemFields.ValidFlag), nameof(ItemFields.UsdPrc),
        nameof(ItemFields.SoUsdPrc), nameof(ItemFields.UpcCode), nameof(ItemFields.Location), nameof(ItemFields.ReorderPoint),
        nameof(ItemFields.Memo1), nameof(ItemFields.Memo2), nameof(ItemFields.Memo3), nameof(ItemFields.Memo4), nameof(ItemFields.Memo5),
        nameof(ItemFields.ItemGrade), nameof(ItemFields.Taxable), nameof(ItemFields.VatKind), nameof(ItemFields.LotManaged),
        nameof(ItemFields.LocationManaged), nameof(ItemFields.ShowComponents),
    ];

    /// <summary>Columns the heading must have (MM-BR-826). Their values may still be blank where the item screen fills a default.</summary>
    public static readonly IReadOnlyList<string> RequiredColumns =
        ["ItemCd", nameof(ItemFields.ItemName), nameof(ItemFields.ItemType), nameof(ItemFields.Unit), nameof(ItemFields.ItemClass)];

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The empty file to fill in: the heading line only.</summary>
    public static string Template => string.Join(",", Columns) + "\r\n";

    /// <summary>The empty file as UTF-8 bytes without a byte order mark.</summary>
    public static byte[] TemplateBytes => StrictUtf8.GetBytes(Template);

    /// <summary>Reads UTF-8 bytes; a leading byte order mark is skipped.</summary>
    /// <exception cref="DomainException">MM-E-826 when the file is over 2 MB or not valid UTF-8.</exception>
    public static string Decode(byte[] content)
    {
        if (content.Length > MaxBytes)
        {
            throw new DomainException(FileCode, MaxBytes);
        }
        try
        {
            var text = StrictUtf8.GetString(content);
            return text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
        }
        catch (DecoderFallbackException)
        {
            throw new DomainException(FileCode, "UTF-8");
        }
    }

    /// <summary>Reads the file and checks each data row like a new item on the item screen (MM-BR-826, MM-BR-827).</summary>
    /// <exception cref="DomainException">MM-E-826 for a file error; no row is checked then.</exception>
    public static ItemUploadCheck Check(string text)
    {
        var records = ReadRecords(text);
        var heading = records.FirstOrDefault(r => !IsBlank(r.Values));
        if (heading.Values is null)
        {
            throw new DomainException(FileCode, RequiredColumns[0]);
        }
        var columns = ReadHeading(heading.Values);
        var data = records.Where(r => r.Line > heading.Line && !IsBlank(r.Values)).ToList();
        if (data.Count > MaxRows)
        {
            throw new DomainException(FileCode, MaxRows);
        }

        var rows = new List<ItemUploadRow>(data.Count);
        var errors = new List<ItemUploadError>();
        foreach (var (line, values) in data)
        {
            var row = line - heading.Line;
            if (values.Count != columns.Count)
            {
                errors.Add(new ItemUploadError(row, null, string.Join(",", values), FileCode));
                continue;
            }
            var byColumn = columns.Select((c, i) => (c, values[i])).ToDictionary(p => p.c, p => p.Item2, StringComparer.Ordinal);
            var (ok, error) = CheckRow(row, byColumn);
            if (ok is not null)
            {
                rows.Add(ok);
            }
            else
            {
                errors.Add(error!);
            }
        }
        return new ItemUploadCheck(data.Count, rows, errors);
    }

    /// <summary>
    /// Rows whose item code, or barcode, an earlier row of the file already has (MM-BR-827, MM-BR-817). The first row keeps it;
    /// each later one is an error MM-E-801 or MM-E-817.
    /// </summary>
    public static IReadOnlyList<ItemUploadError> FindDuplicates(IEnumerable<ItemUploadRow> rows)
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        var barcodes = new HashSet<string>(StringComparer.Ordinal);
        var errors = new List<ItemUploadError>();
        foreach (var row in rows)
        {
            var item = row.Item;
            if (!codes.Add(item.ItemCd))
            {
                errors.Add(new ItemUploadError(row.Row, "ItemCd", item.ItemCd, Item.InvalidCodeCode));
            }
            else if (item.Fields.UpcCode is { } upc && !barcodes.Add(upc))
            {
                errors.Add(new ItemUploadError(row.Row, nameof(ItemFields.UpcCode), upc, ItemBarcode.DuplicateCode));
            }
        }
        return errors;
    }

    // MM-BR-827: the same defaults, normalization and checks as a new item on the item screen; the first wrong value is the error
    private static (ItemUploadRow? Row, ItemUploadError? Error) CheckRow(int row, Dictionary<string, string> values)
    {
        string? Text(string column) => values.GetValueOrDefault(column);
        var numbers = new Dictionary<string, decimal?>();
        foreach (var column in new[] { nameof(ItemFields.UsdPrc), nameof(ItemFields.SoUsdPrc), nameof(ItemFields.ReorderPoint) })
        {
            if (!TryNumber(Text(column), out var number))
            {
                return (null, new ItemUploadError(row, column, Text(column), FileCode));
            }
            numbers[column] = number;
        }
        var flags = new Dictionary<string, bool?>();
        foreach (var column in new[]
        {
            nameof(ItemFields.Taxable), nameof(ItemFields.LotManaged), nameof(ItemFields.LocationManaged), nameof(ItemFields.ShowComponents),
        })
        {
            if (!TryFlag(Text(column), out var flag))
            {
                return (null, new ItemUploadError(row, column, Text(column), FileCode));
            }
            flags[column] = flag;
        }

        var fields = new ItemFields(
            Text(nameof(ItemFields.ItemName)), Text(nameof(ItemFields.ItemName2)), Text(nameof(ItemFields.ItemDesc)),
            Text(nameof(ItemFields.ItemType)), Text(nameof(ItemFields.Unit)), Text(nameof(ItemFields.ItemClass)),
            Text(nameof(ItemFields.ValidFlag)), numbers[nameof(ItemFields.UsdPrc)], numbers[nameof(ItemFields.SoUsdPrc)],
            Text(nameof(ItemFields.UpcCode)), Text(nameof(ItemFields.Location)), numbers[nameof(ItemFields.ReorderPoint)],
            Text(nameof(ItemFields.Memo1)), Text(nameof(ItemFields.Memo2)), Text(nameof(ItemFields.Memo3)), Text(nameof(ItemFields.Memo4)),
            Text(nameof(ItemFields.Memo5)), Text(nameof(ItemFields.ItemGrade)), flags[nameof(ItemFields.Taxable)],
            Text(nameof(ItemFields.VatKind)), flags[nameof(ItemFields.LotManaged)], flags[nameof(ItemFields.LocationManaged)],
            flags[nameof(ItemFields.ShowComponents)]);
        try
        {
            return (new ItemUploadRow(row, Item.Create(Text("ItemCd"), fields), values), null);
        }
        catch (FieldErrorsException e)
        {
            // The file reports one error per row with the column heading; a too long text keeps the upload code MM-E-825
            var first = e.Errors[0];
            var column = FieldValues.PropertyName(first.Field);
            var code = first.Code == ValidationCodes.MaxLength ? Item.TooLongCode : first.Code;
            return (null, new ItemUploadError(row, column, Text(column), code));
        }
        catch (DomainException e)
        {
            var column = ColumnOf(e);
            return (null, new ItemUploadError(row, column, column is null ? null : Text(column), e.Code));
        }
    }

    // The column a DomainException of Item.Create is about: MM-E-802, 803 and 825 name the property
    private static string? ColumnOf(DomainException e) => e.Code switch
    {
        Item.InvalidCodeCode => "ItemCd",
        Item.RequiredCode or Item.NegativeCode or Item.TooLongCode when e.Args.Count > 0 => e.Args[0] as string,
        Item.InvalidVatKindCode => nameof(ItemFields.VatKind),
        Item.LocationNotAllowedCode => nameof(ItemFields.LocationManaged),
        Mm.Lots.LotRules.ManagementCode => nameof(ItemFields.LotManaged),
        _ => null,
    };

    private static bool TryNumber(string? text, out decimal? number)
    {
        number = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }
        if (decimal.TryParse(text.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            number = value;
            return true;
        }
        return false;
    }

    private static bool TryFlag(string? text, out bool? flag)
    {
        flag = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }
        if (bool.TryParse(text.Trim(), out var value))
        {
            flag = value;
            return true;
        }
        return false;
    }

    // MM-BR-826: known names only (case-insensitive), each once, and every required one
    private static List<string> ReadHeading(IReadOnlyList<string> names)
    {
        var columns = new List<string>(names.Count);
        foreach (var name in names.Select(n => n.Trim()))
        {
            var column = Columns.FirstOrDefault(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new DomainException(FileCode, name);
            if (columns.Contains(column))
            {
                throw new DomainException(FileCode, column);
            }
            columns.Add(column);
        }
        if (RequiredColumns.FirstOrDefault(c => !columns.Contains(c)) is { } missing)
        {
            throw new DomainException(FileCode, missing);
        }
        return columns;
    }

    private static bool IsBlank(IReadOnlyList<string> values) => values.All(string.IsNullOrWhiteSpace);

    // RFC 4180 CSV: values in double quotes may hold commas, line breaks and doubled quotes. Line is the 1-based line a record starts on
    private static List<(int Line, IReadOnlyList<string> Values)> ReadRecords(string text)
    {
        var records = new List<(int, IReadOnlyList<string>)>();
        var values = new List<string>();
        var value = new StringBuilder();
        var line = 1;
        var start = 1;
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    value.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    line += c == '\n' ? 1 : 0;
                    value.Append(c);
                }
                continue;
            }
            switch (c)
            {
                case '"' when value.ToString().Trim().Length == 0:
                    value.Clear();
                    quoted = true;
                    break;
                case ',':
                    values.Add(value.ToString());
                    value.Clear();
                    break;
                case '\r' or '\n':
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }
                    values.Add(value.ToString());
                    value.Clear();
                    records.Add((start, values));
                    values = [];
                    line++;
                    start = line;
                    break;
                default:
                    value.Append(c);
                    break;
            }
        }
        if (quoted)
        {
            throw new DomainException(FileCode, "\"");
        }
        if (values.Count > 0 || value.Length > 0)
        {
            values.Add(value.ToString());
            records.Add((start, values));
        }
        return records;
    }
}
