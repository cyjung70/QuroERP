using System.Globalization;
using System.Text;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Validation;

namespace QuroErp.Domain.Sd.Customers;

/// <summary>One data row of a customer file: its line number in the file and the cells by column name, as read.</summary>
public sealed record CustomerUploadRow(int RowNo, IReadOnlyDictionary<string, string> Cells)
{
    /// <summary>The cell of the column as read, or null when the file has no such column or the cell is blank.</summary>
    public string? Cell(string column) => Cells.TryGetValue(column, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}

/// <summary>A wrong row (SD-BR-317): line number, column, the value as read, the message code and its args.</summary>
public sealed record CustomerUploadError(int RowNo, string Column, string? Value, string Reason, IReadOnlyList<string> Args);

/// <summary>A row read into customer values (SD-BR-316). TaxCode is the code of the taxCode column, resolved by the caller.</summary>
public sealed record CustomerUploadValues(string? CName, CustomerFields Fields, string? TaxCode);

/// <summary>
/// Customer files (SD-BR-315, SD-BR-316, SD-BR-334): UTF-8 CSV text whose first line is the header. Column names are the customer
/// API property names, any case and order; cName, phone1, rep and zipCode are required. Unknown or repeated columns, or a missing
/// required column, make the whole file wrong and no row is checked. Blank lines are skipped. A file is at most 2 MB and 5,000
/// rows. Cells may be quoted ("a, b" and "say ""hi""").
/// </summary>
public static class CustomerUploadFile
{
    /// <summary>The file cannot be read (SD-BR-315). Args: the reason (one of the *Problem values) and a detail (column or line).</summary>
    public const string FileCode = "SD-E-315";

    /// <summary>Some rows are wrong, so no row is saved (SD-BR-317). Arg: number of wrong rows.</summary>
    public const string ErrorRowsCode = "SD-E-317";

    public const string SizeProblem = "SIZE";
    public const string RowsProblem = "ROWS";
    public const string EncodingProblem = "ENCODING";
    public const string EmptyProblem = "EMPTY";
    public const string FormatProblem = "FORMAT";
    public const string UnknownColumnProblem = "UNKNOWN_COLUMN";
    public const string DuplicateColumnProblem = "DUPLICATE_COLUMN";
    public const string MissingColumnProblem = "MISSING_COLUMN";

    /// <summary>Row problem with SD-E-315: more cells than header columns. Detail: the number of cells.</summary>
    public const string CellCountProblem = "CELL_COUNT";

    /// <summary>Row problem with SD-E-315: a number or date that is not in the right form. Detail: the column.</summary>
    public const string ValueProblem = "VALUE";

    public const int MaxBytes = 2 * 1024 * 1024;
    public const int MaxRows = 5000;

    public const string CName = "cName";
    public const string ShipName = "shipName";
    public const string Contact = "contact";
    public const string Contact2 = "contact2";
    public const string Phone1 = "phone1";
    public const string Phone2 = "phone2";
    public const string Phone3 = "phone3";
    public const string FaxNo = "faxNo";
    public const string Email = "email";
    public const string Rep = "rep";
    public const string PriceLevel = "priceLevel";
    public const string FreightCharge = "freightCharge";
    public const string Remarks = "remarks";
    public const string Memo2 = "memo2";
    public const string Memo3 = "memo3";
    public const string Terms = "terms";
    public const string ValidFlag = "validFlag";
    public const string Addr1 = "addr1";
    public const string Addr2 = "addr2";
    public const string City = "city";
    public const string State = "state";
    public const string Country = "country";
    public const string ZipCode = "zipCode";
    public const string ShipAddr1 = "shipAddr1";
    public const string ShipAddr2 = "shipAddr2";
    public const string ShipCity = "shipCity";
    public const string ShipState = "shipState";
    public const string ShipCountry = "shipCountry";
    public const string ShipZipCode = "shipZipCode";
    public const string ShipPhone = "shipPhone";
    public const string ShipFax = "shipFax";
    public const string CreditLimit = "creditLimit";
    public const string DcStatus = "dcStatus";
    public const string StartDt = "startDt";
    public const string BillingFlow = "billingFlow";
    public const string CurrencyCode = "currencyCode";
    public const string TaxCode = "taxCode";
    public const string TaxCodeId = "taxCodeId";
    public const string TaxPartyType = "taxPartyType";
    public const string BusinessRegNo = "businessRegNo";
    public const string CeoName = "ceoName";
    public const string BusinessType = "businessType";
    public const string BusinessItem = "businessItem";

    /// <summary>The columns of the empty file, in screen order. taxCodeId is also read, but a file uses only one of the two.</summary>
    public static IReadOnlyList<string> TemplateColumns { get; } =
    [
        CName, ShipName, Contact, Contact2, Phone1, Phone2, Phone3, FaxNo, Email, Rep, PriceLevel, FreightCharge, Remarks, Memo2, Memo3,
        Terms, ValidFlag, Addr1, Addr2, City, State, Country, ZipCode, ShipAddr1, ShipAddr2, ShipCity, ShipState, ShipCountry,
        ShipZipCode, ShipPhone, ShipFax, CreditLimit, DcStatus, StartDt, BillingFlow, CurrencyCode, TaxCode, TaxPartyType,
        BusinessRegNo, CeoName, BusinessType, BusinessItem,
    ];

    public static IReadOnlyList<string> RequiredColumns { get; } = [CName, Phone1, Rep, ZipCode];

    private static readonly Dictionary<string, string> Known =
        TemplateColumns.Append(TaxCodeId).ToDictionary(c => c, c => c, StringComparer.OrdinalIgnoreCase);

    /// <summary>The empty file: the header line only, with a byte order mark so spreadsheets open it as UTF-8.</summary>
    public static byte[] Template() =>
        [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(string.Join(',', TemplateColumns) + "\r\n")];

    /// <summary>Reads the header and the rows (SD-BR-315). The values are not checked here.</summary>
    /// <exception cref="DomainException">SD-E-315 for a file that is too large, not UTF-8, not CSV, or has wrong columns.</exception>
    public static IReadOnlyList<CustomerUploadRow> Parse(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > MaxBytes)
        {
            throw new DomainException(FileCode, SizeProblem, MaxBytes.ToString(CultureInfo.InvariantCulture));
        }
        string text;
        try
        {
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(content);
        }
        catch (DecoderFallbackException)
        {
            throw new DomainException(FileCode, EncodingProblem, "");
        }

        var records = ReadRecords(text.TrimStart('﻿')).Where(r => r.Cells.Any(c => !string.IsNullOrWhiteSpace(c))).ToList();
        if (records.Count == 0)
        {
            throw new DomainException(FileCode, EmptyProblem, "");
        }
        var columns = Header(records[0].Cells);
        if (records.Count - 1 > MaxRows)
        {
            throw new DomainException(FileCode, RowsProblem, MaxRows.ToString(CultureInfo.InvariantCulture));
        }

        return records.Skip(1).Select(r =>
        {
            var cells = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < columns.Count; i++)
            {
                cells[columns[i]] = i < r.Cells.Count ? r.Cells[i] : "";
            }
            if (r.Cells.Count > columns.Count)
            {
                // Kept with the row: the extra cells make it a wrong row (CellCount)
                cells[""] = r.Cells.Count.ToString(CultureInfo.InvariantCulture);
            }
            return new CustomerUploadRow(r.LineNo, cells);
        }).ToList();
    }

    /// <summary>
    /// The row as customer values, or the cells that are not in the right form (SD-BR-315): more cells than columns, a credit limit
    /// that is not a number, a start date that is not yyyy-MM-dd, a tax code id that is not a whole number.
    /// </summary>
    public static (CustomerUploadValues? Values, IReadOnlyList<CustomerUploadError> Errors) Read(CustomerUploadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var errors = new List<CustomerUploadError>();
        if (row.Cells.TryGetValue("", out var count))
        {
            errors.Add(new CustomerUploadError(row.RowNo, "", null, FileCode, [CellCountProblem, count]));
        }

        decimal? creditLimit = null;
        if (row.Cell(CreditLimit) is { } limitText)
        {
            if (decimal.TryParse(limitText.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var limit))
            {
                creditLimit = limit;
            }
            else
            {
                errors.Add(ValueError(row, CreditLimit));
            }
        }
        DateOnly? startDt = null;
        if (row.Cell(StartDt) is { } dateText)
        {
            if (DateOnly.TryParseExact(dateText.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                startDt = date;
            }
            else
            {
                errors.Add(ValueError(row, StartDt));
            }
        }
        long? taxCodeId = null;
        if (row.Cell(TaxCodeId) is { } idText)
        {
            if (long.TryParse(idText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                taxCodeId = id;
            }
            else
            {
                errors.Add(ValueError(row, TaxCodeId));
            }
        }
        if (errors.Count > 0)
        {
            return (null, errors);
        }

        var fields = new CustomerFields(
            row.Cell(ShipName), row.Cell(Contact), row.Cell(Contact2), row.Cell(Phone1), row.Cell(Phone2), row.Cell(Phone3),
            row.Cell(FaxNo), row.Cell(Email), row.Cell(Rep), row.Cell(PriceLevel), row.Cell(FreightCharge), row.Cell(Remarks),
            row.Cell(Memo2), row.Cell(Memo3), row.Cell(Terms), row.Cell(ValidFlag), row.Cell(Addr1), row.Cell(Addr2), row.Cell(City),
            row.Cell(State), row.Cell(Country), row.Cell(ZipCode), row.Cell(ShipAddr1), row.Cell(ShipAddr2), row.Cell(ShipCity),
            row.Cell(ShipState), row.Cell(ShipCountry), row.Cell(ShipZipCode), row.Cell(ShipPhone), row.Cell(ShipFax), creditLimit,
            row.Cell(DcStatus), startDt, row.Cell(BillingFlow), row.Cell(CurrencyCode), taxCodeId, row.Cell(TaxPartyType),
            row.Cell(BusinessRegNo), row.Cell(CeoName), row.Cell(BusinessType), row.Cell(BusinessItem));
        return (new CustomerUploadValues(row.Cell(CName), fields, row.Cell(TaxCode)?.Trim().ToUpperInvariant()), []);
    }

    /// <summary>
    /// The wrong row for a refused customer check (SD-BR-316): the column the message is about and its value as read.
    /// </summary>
    public static CustomerUploadError ErrorOf(CustomerUploadRow row, DomainException exception)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is FieldErrorsException fields)
        {
            // The file reports one error per row; a too long text keeps the upload code SD-E-314
            var first = fields.Errors[0];
            var property = FieldValues.PropertyName(first.Field);
            var cell = Known.TryGetValue(property, out var heading) ? heading : "";
            object[] args = first.Code == ValidationCodes.MaxLength ? [property, .. first.Args] : [.. first.Args];
            return new CustomerUploadError(
                row.RowNo, cell, cell.Length == 0 ? null : row.Cell(cell), first.Code == ValidationCodes.MaxLength ? Customer.InvalidTextCode : first.Code,
                [.. args.Select(a => Convert.ToString(a, CultureInfo.InvariantCulture) ?? "")]);
        }
        var column = exception.Code switch
        {
            Customer.ShipZipCodeRequiredCode => ShipZipCode,
            Customer.BillingFlowCode => BillingFlow,
            Customer.DuplicateNameCode => CName,
            Customer.CurrencyCode => CurrencyCode,
            Customer.TaxCodeCode or Customer.UsTaxCodeRequiredCode => row.Cells.ContainsKey(TaxCode) ? TaxCode : TaxCodeId,
            BusinessRegistrationNo.InvalidCode => BusinessRegNo,
            _ when exception.Args.Count > 0 && exception.Args[0] is string property && Known.TryGetValue(property, out var known) => known,
            _ => "",
        };
        return new CustomerUploadError(
            row.RowNo, column, column.Length == 0 ? null : row.Cell(column), exception.Code,
            [.. exception.Args.Select(a => Convert.ToString(a, CultureInfo.InvariantCulture) ?? "")]);
    }

    private static CustomerUploadError ValueError(CustomerUploadRow row, string column) =>
        new(row.RowNo, column, row.Cell(column), FileCode, [ValueProblem, column]);

    private static List<string> Header(List<string> cells)
    {
        var columns = new List<string>(cells.Count);
        foreach (var raw in cells)
        {
            var name = raw.Trim();
            if (!Known.TryGetValue(name, out var column))
            {
                throw new DomainException(FileCode, UnknownColumnProblem, name);
            }
            if (columns.Contains(column))
            {
                throw new DomainException(FileCode, DuplicateColumnProblem, column);
            }
            columns.Add(column);
        }
        // taxCode and taxCodeId give the same value: a file uses one
        if (columns.Contains(TaxCode) && columns.Contains(TaxCodeId))
        {
            throw new DomainException(FileCode, DuplicateColumnProblem, TaxCodeId);
        }
        foreach (var required in RequiredColumns.Where(r => !columns.Contains(r)))
        {
            throw new DomainException(FileCode, MissingColumnProblem, required);
        }
        return columns;
    }

    // RFC 4180 records: comma separated, CRLF or LF line ends, quoted cells may hold commas, line ends and doubled quotes
    private static List<(int LineNo, List<string> Cells)> ReadRecords(string text)
    {
        var records = new List<(int, List<string>)>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var line = 1;
        var recordLine = 1;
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
                case ',':
                    cells.Add(cell.ToString());
                    cell.Clear();
                    afterQuote = false;
                    break;
                case '\r' when i + 1 < text.Length && text[i + 1] == '\n':
                    break;
                case '\r' or '\n':
                    cells.Add(cell.ToString());
                    records.Add((recordLine, cells));
                    cells = [];
                    cell.Clear();
                    afterQuote = false;
                    line++;
                    recordLine = line;
                    break;
                case '"' when cell.ToString().Trim().Length == 0 && !afterQuote:
                    cell.Clear();
                    quoted = true;
                    break;
                default:
                    if (afterQuote && !char.IsWhiteSpace(c))
                    {
                        throw new DomainException(FileCode, FormatProblem, line.ToString(CultureInfo.InvariantCulture));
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
            throw new DomainException(FileCode, FormatProblem, recordLine.ToString(CultureInfo.InvariantCulture));
        }
        if (cell.Length > 0 || cells.Count > 0)
        {
            cells.Add(cell.ToString());
            records.Add((recordLine, cells));
        }
        return records;
    }
}
