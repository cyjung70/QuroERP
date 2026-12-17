using System.Globalization;
using System.Text;
using QuroErp.Domain.Common;
using QuroErp.Validation;

namespace QuroErp.Domain.Mm.Vendors;

/// <summary>One data row of a vendor upload file: its 1-based number (header and blank lines not counted) and its cells.</summary>
/// <param name="Values">Cell text by column name as <see cref="VendorUpload.Columns"/> spells it.</param>
public sealed record VendorUploadRow(int Row, IReadOnlyDictionary<string, string> Values)
{
    /// <summary>The raw cell text of the column; null when the file has no such column.</summary>
    public string? ValueOf(string? column) => column is not null && Values.TryGetValue(column, out var value) ? value : null;
}

/// <summary>A row the upload cannot save (MM-BR-862). Reason is a message code; Args are its arguments.</summary>
public sealed record VendorUploadError(int Row, string? Column, string? Value, string Reason, IReadOnlyList<object> Args);

/// <summary>Vendor upload file (MM-UC-028): the CSV form (MM-BR-860) and the row checks the Domain can do alone (MM-BR-861).</summary>
public static class VendorUpload
{
    /// <summary>The file cannot be read. Args: what is wrong (<see cref="FileProblem"/>), and the column, limit or line.</summary>
    public const string FileErrorCode = "MM-E-860";

    /// <summary>Rows have errors; nothing is saved. Arg: the number of error rows.</summary>
    public const string RowErrorsCode = "MM-E-862";

    /// <summary>File size limit: 2 MB.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>Data row limit.</summary>
    public const int MaxRows = 5000;

    /// <summary>What is wrong with a file, the first argument of <see cref="FileErrorCode"/>.</summary>
    public static class FileProblem
    {
        public const string Empty = "Empty";
        public const string TooLarge = "TooLarge";
        public const string TooManyRows = "TooManyRows";
        public const string NotUtf8 = "NotUtf8";
        public const string BadQuote = "BadQuote";
        public const string MissingColumn = "MissingColumn";
        public const string UnknownColumn = "UnknownColumn";
        public const string DuplicateColumn = "DuplicateColumn";
        public const string ColumnCount = "ColumnCount";
    }

    /// <summary>The columns a file may have: the vendor API property names (MM-BR-860), in template order.</summary>
    public static readonly IReadOnlyList<string> Columns =
    [
        nameof(Vendor.VName),
        nameof(VendorFields.Contact),
        nameof(VendorFields.Contact2),
        nameof(VendorFields.Phone1),
        nameof(VendorFields.Phone2),
        nameof(VendorFields.Phone3),
        nameof(VendorFields.FaxNo),
        nameof(VendorFields.Email),
        nameof(VendorFields.Terms),
        nameof(VendorFields.ValidFlag),
        nameof(VendorFields.Remarks),
        nameof(VendorFields.Addr1),
        nameof(VendorFields.Addr2),
        nameof(VendorFields.City),
        nameof(VendorFields.State),
        nameof(VendorFields.Country),
        nameof(VendorFields.ZipCode),
        nameof(VendorFields.ShipAddr1),
        nameof(VendorFields.ShipAddr2),
        nameof(VendorFields.ShipCity),
        nameof(VendorFields.ShipState),
        nameof(VendorFields.ShipCountry),
        nameof(VendorFields.ShipZipCode),
        nameof(VendorFields.VendorPrice),
        nameof(VendorFields.CurrencyCode),
        nameof(VendorFields.TaxCodeId),
        nameof(VendorFields.TaxPartyType),
        nameof(VendorFields.BusinessRegNo),
        nameof(VendorFields.CeoName),
        nameof(VendorFields.BusinessType),
        nameof(VendorFields.BusinessItem),
    ];

    /// <summary>Columns every file must have (MM-BR-860, the MM-BR-851 required values).</summary>
    public static readonly IReadOnlyList<string> RequiredColumns =
        [nameof(Vendor.VName), nameof(VendorFields.Phone1), nameof(VendorFields.ZipCode)];

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The empty template: a UTF-8 byte order mark (so spreadsheets read it as UTF-8) and the header line.</summary>
    public static byte[] Template() => [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(string.Join(',', Columns) + "\r\n")];

    /// <summary>
    /// Reads a CSV file (MM-BR-860): UTF-8 with or without a byte order mark, a header of column names (case ignored, any order),
    /// blank lines ignored. Rows are not checked here.
    /// </summary>
    /// <exception cref="DomainException">MM-E-860 when the file cannot be read; no row is returned then.</exception>
    public static IReadOnlyList<VendorUploadRow> Parse(ReadOnlySpan<byte> content)
    {
        if (content.Length > MaxBytes)
        {
            throw new DomainException(FileErrorCode, FileProblem.TooLarge, MaxBytes);
        }
        if (content.StartsWith(Encoding.UTF8.Preamble))
        {
            content = content[Encoding.UTF8.Preamble.Length..];
        }
        string text;
        try
        {
            text = StrictUtf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            throw new DomainException(FileErrorCode, FileProblem.NotUtf8);
        }

        var records = ReadRecords(text).Where(r => r.Cells.Any(c => !string.IsNullOrWhiteSpace(c))).ToList();
        if (records.Count == 0)
        {
            throw new DomainException(FileErrorCode, FileProblem.Empty);
        }
        var header = Header(records[0].Cells);
        var data = records.Skip(1).ToList();
        if (data.Count == 0)
        {
            throw new DomainException(FileErrorCode, FileProblem.Empty);
        }
        if (data.Count > MaxRows)
        {
            throw new DomainException(FileErrorCode, FileProblem.TooManyRows, MaxRows);
        }

        var rows = new List<VendorUploadRow>(data.Count);
        foreach (var record in data)
        {
            if (record.Cells.Count != header.Count)
            {
                throw new DomainException(FileErrorCode, FileProblem.ColumnCount, record.Line);
            }
            var values = new Dictionary<string, string>(header.Count, StringComparer.Ordinal);
            for (var i = 0; i < header.Count; i++)
            {
                values[header[i]] = record.Cells[i];
            }
            rows.Add(new VendorUploadRow(rows.Count + 1, values));
        }
        return rows;
    }

    /// <summary>
    /// Checks one row as the vendor screen checks a new vendor (MM-BR-861: MM-BR-851~854, 856, 859, 872) and returns the vendor to
    /// save, or the first error. Code values, currency, tax code and name uniqueness need the database and are checked by the
    /// caller.
    /// </summary>
    /// <param name="krCompany">The company country is KR (MM-BR-872).</param>
    public static (Vendor? Vendor, VendorUploadError? Error) Check(VendorUploadRow row, bool krCompany)
    {
        var taxCodeId = row.ValueOf(nameof(VendorFields.TaxCodeId));
        long? parsedTaxCodeId = null;
        if (!string.IsNullOrWhiteSpace(taxCodeId))
        {
            if (!long.TryParse(taxCodeId.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                return (null, Error(row, nameof(VendorFields.TaxCodeId), Vendor.TaxCodeCode, taxCodeId));
            }
            parsedTaxCodeId = id;
        }
        try
        {
            return (Vendor.Create(row.ValueOf(nameof(Vendor.VName)), ToFields(row, parsedTaxCodeId), krCompany), null);
        }
        catch (FieldErrorsException e)
        {
            // The file reports one error per row; a too long text keeps the upload codes MM-E-856 and MM-E-859
            var first = e.Errors[0];
            var column = FieldValues.PropertyName(first.Field);
            return first.Code != ValidationCodes.MaxLength
                ? (null, Error(row, column, first.Code, [.. first.Args]))
                : column == nameof(VendorFields.Remarks)
                    ? (null, Error(row, column, Vendor.RemarksTooLongCode, [.. first.Args]))
                    : (null, Error(row, column, Vendor.InvalidTextCode, [column, .. first.Args]));
        }
        catch (DomainException e)
        {
            return (null, Error(row, ColumnOf(e), e.Code, [.. e.Args]));
        }
    }

    /// <summary>
    /// Rows whose name an earlier row of the file already has (MM-BR-861). Rows without a name are left to <see cref="Check"/>.
    /// </summary>
    public static IReadOnlyList<VendorUploadError> FindDuplicateNames(IEnumerable<VendorUploadRow> rows)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var errors = new List<VendorUploadError>();
        foreach (var row in rows)
        {
            if (Vendor.NormalizeName(row.ValueOf(nameof(Vendor.VName))) is { } name && !seen.Add(name))
            {
                errors.Add(Error(row, nameof(Vendor.VName), Vendor.DuplicateNameCode, name));
            }
        }
        return errors;
    }

    /// <summary>An error on a column of the row; the value is the row's cell text of that column.</summary>
    public static VendorUploadError Error(VendorUploadRow row, string? column, string reason, params object[] args) =>
        new(row.Row, column, row.ValueOf(column), reason, args);

    // The column the Domain error is about: the property name argument, or the field the code is about
    private static string? ColumnOf(DomainException e) => e.Code switch
    {
        Vendor.RequiredCode or Vendor.InvalidTextCode or Vendor.KrPartyTypeCode or Vendor.KrBusinessRequiredCode
            when e.Args.Count > 0 && e.Args[0] is string column => column,
        Vendor.ShipZipCodeRequiredCode => nameof(VendorFields.ShipZipCode),
        Vendor.RemarksTooLongCode => nameof(VendorFields.Remarks),
        _ => null,
    };

    private static VendorFields ToFields(VendorUploadRow r, long? taxCodeId) => new(
        Contact: r.ValueOf(nameof(VendorFields.Contact)),
        Contact2: r.ValueOf(nameof(VendorFields.Contact2)),
        Phone1: r.ValueOf(nameof(VendorFields.Phone1)),
        Phone2: r.ValueOf(nameof(VendorFields.Phone2)),
        Phone3: r.ValueOf(nameof(VendorFields.Phone3)),
        FaxNo: r.ValueOf(nameof(VendorFields.FaxNo)),
        Email: r.ValueOf(nameof(VendorFields.Email)),
        Terms: r.ValueOf(nameof(VendorFields.Terms)),
        ValidFlag: r.ValueOf(nameof(VendorFields.ValidFlag)),
        Remarks: r.ValueOf(nameof(VendorFields.Remarks)),
        Addr1: r.ValueOf(nameof(VendorFields.Addr1)),
        Addr2: r.ValueOf(nameof(VendorFields.Addr2)),
        City: r.ValueOf(nameof(VendorFields.City)),
        State: r.ValueOf(nameof(VendorFields.State)),
        Country: r.ValueOf(nameof(VendorFields.Country)),
        ZipCode: r.ValueOf(nameof(VendorFields.ZipCode)),
        ShipAddr1: r.ValueOf(nameof(VendorFields.ShipAddr1)),
        ShipAddr2: r.ValueOf(nameof(VendorFields.ShipAddr2)),
        ShipCity: r.ValueOf(nameof(VendorFields.ShipCity)),
        ShipState: r.ValueOf(nameof(VendorFields.ShipState)),
        ShipCountry: r.ValueOf(nameof(VendorFields.ShipCountry)),
        ShipZipCode: r.ValueOf(nameof(VendorFields.ShipZipCode)),
        VendorPrice: r.ValueOf(nameof(VendorFields.VendorPrice)),
        CurrencyCode: r.ValueOf(nameof(VendorFields.CurrencyCode)),
        TaxCodeId: taxCodeId,
        TaxPartyType: r.ValueOf(nameof(VendorFields.TaxPartyType)),
        BusinessRegNo: r.ValueOf(nameof(VendorFields.BusinessRegNo)),
        CeoName: r.ValueOf(nameof(VendorFields.CeoName)),
        BusinessType: r.ValueOf(nameof(VendorFields.BusinessType)),
        BusinessItem: r.ValueOf(nameof(VendorFields.BusinessItem)));

    // Column names as Columns spells them; unknown, repeated or missing required columns are file errors
    private static List<string> Header(List<string> cells)
    {
        var header = new List<string>(cells.Count);
        foreach (var cell in cells)
        {
            var name = cell.Trim();
            var column = Columns.FirstOrDefault(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new DomainException(FileErrorCode, FileProblem.UnknownColumn, name);
            if (header.Contains(column))
            {
                throw new DomainException(FileErrorCode, FileProblem.DuplicateColumn, column);
            }
            header.Add(column);
        }
        foreach (var required in RequiredColumns)
        {
            if (!header.Contains(required))
            {
                throw new DomainException(FileErrorCode, FileProblem.MissingColumn, required);
            }
        }
        return header;
    }

    // RFC 4180: comma separated, double quotes around a cell, "" inside quotes, line breaks allowed inside quotes
    private static IEnumerable<(int Line, List<string> Cells)> ReadRecords(string text)
    {
        var line = 1;
        var start = 1;
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var afterQuote = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        cell.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = false;
                        afterQuote = true;
                    }
                }
                else
                {
                    if (c == '\n')
                    {
                        line++;
                    }
                    cell.Append(c);
                }
                continue;
            }
            switch (c)
            {
                case '"' when cell.Length == 0 && !afterQuote:
                    quoted = true;
                    break;
                case '"':
                    throw new DomainException(FileErrorCode, FileProblem.BadQuote, line);
                case ',':
                    cells.Add(cell.ToString());
                    cell.Clear();
                    afterQuote = false;
                    break;
                case '\r':
                    break;
                case '\n':
                    cells.Add(cell.ToString());
                    yield return (start, cells);
                    cells = [];
                    cell.Clear();
                    afterQuote = false;
                    start = ++line;
                    break;
                default:
                    if (afterQuote && !char.IsWhiteSpace(c))
                    {
                        throw new DomainException(FileErrorCode, FileProblem.BadQuote, line);
                    }
                    if (!afterQuote)
                    {
                        cell.Append(c);
                    }
                    break;
            }
        }
        if (quoted)
        {
            throw new DomainException(FileErrorCode, FileProblem.BadQuote, start);
        }
        if (cells.Count > 0 || cell.Length > 0)
        {
            cells.Add(cell.ToString());
            yield return (start, cells);
        }
    }
}
