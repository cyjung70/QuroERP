using System.Globalization;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Mm.UnplannedReceipts;

/// <summary>One usable row of a line file: its line number, item code (upper case), qty and amount.</summary>
public sealed record UnplannedReceiptFileRow(int LineNo, string ItemCd, decimal UrQty, decimal UrAmt);

/// <summary>A row the file cannot use (MM-BR-210): line number, the value as read and the reason.</summary>
public sealed record UnplannedReceiptFileError(int LineNo, string Value, string Reason);

/// <summary>
/// Unplanned receipt line files (MM-BR-209~211): UTF-8 CSV text, one "item code,qty,amount" per line, no heading, blank lines
/// ignored, at most 1 MB and 1,000 lines. The rows only fill the screen grid; saving follows the unplanned receipt save rules.
/// </summary>
public static class UnplannedReceiptLineFile
{
    /// <summary>The file is over 1 MB or 1,000 lines (MM-BR-209). Args: max bytes, max lines.</summary>
    public const string FileCode = "MM-E-209";

    /// <summary>Some rows cannot be used, so no row is added (MM-BR-210). Arg: number of error rows.</summary>
    public const string ErrorRowsCode = "MM-E-210";

    /// <summary>Reason: the row is not "item code,qty,amount".</summary>
    public const string FormatReason = "FORMAT";

    /// <summary>Reason: the qty is not a number above 0 (MM-BR-201).</summary>
    public const string QtyReason = "QTY";

    /// <summary>Reason: the amount is not a number of 0 or more (MM-BR-203).</summary>
    public const string AmountReason = "AMOUNT";

    /// <summary>Reason: no item has this code (MM-BR-210).</summary>
    public const string NotFoundReason = "NOT_FOUND";

    /// <summary>Reason: the item is not in use (MM-BR-210).</summary>
    public const string NotInUseReason = "NOT_IN_USE";

    /// <summary>Reason: the item keeps no stock, a Service (MM-BR-202).</summary>
    public const string NotStockReason = "NOT_STOCK";

    public const int MaxBytes = 1024 * 1024;
    public const int MaxLines = 1000;

    /// <summary>Reads the rows and the format, qty and amount errors (MM-BR-209).</summary>
    /// <exception cref="DomainException">MM-E-209 when the file is over 1 MB or 1,000 lines.</exception>
    public static (IReadOnlyList<UnplannedReceiptFileRow> Rows, IReadOnlyList<UnplannedReceiptFileError> Errors) Parse(string text, long byteLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        if (byteLength > MaxBytes || lines.Count(l => !string.IsNullOrWhiteSpace(l)) > MaxLines)
        {
            throw new DomainException(FileCode, MaxBytes, MaxLines);
        }
        var rows = new List<UnplannedReceiptFileRow>();
        var errors = new List<UnplannedReceiptFileError>();
        foreach (var (raw, index) in lines.Select((l, i) => (l.Trim().TrimStart('﻿'), i + 1)))
        {
            if (raw.Length == 0)
            {
                continue;
            }
            var parts = raw.Split(',');
            if (parts.Length != 3 || parts[0].Trim().Length == 0)
            {
                errors.Add(new UnplannedReceiptFileError(index, raw, FormatReason));
                continue;
            }
            if (!TryNumber(parts[1], out var qty) || qty <= 0)
            {
                errors.Add(new UnplannedReceiptFileError(index, raw, QtyReason));
                continue;
            }
            if (!TryNumber(parts[2], out var amount))
            {
                errors.Add(new UnplannedReceiptFileError(index, raw, AmountReason));
                continue;
            }
            rows.Add(new UnplannedReceiptFileRow(index, parts[0].Trim().ToUpperInvariant(), qty, amount));
        }
        return (rows, errors);
    }

    // A plain number with an optional decimal point: no sign, so a negative amount is not a number of 0 or more
    private static bool TryNumber(string text, out decimal value) =>
        decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
}
