using System.Globalization;
using QuroErp.Domain.Bc.Items;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Domain.Mm.UnplannedReceipts;

/// <summary>One usable row of a line file: its line number, item code (upper case), quantity and amount.</summary>
public sealed record UnplannedReceiptFileRow(int LineNo, string ItemCd, decimal Qty, decimal Amount);

/// <summary>
/// A row the file cannot use (MM-BR-210): line number, the column key of the wrong value (null when no single column is wrong,
/// e.g. a row without three columns), the value as read from that column (the whole row when there is no column) and the reason
/// code.
/// </summary>
public sealed record UnplannedReceiptFileError(int LineNo, string? Column, string Value, string Reason);

/// <summary>The item master values a file row is checked against (MM-BR-202).</summary>
public sealed record UnplannedReceiptFileItem(string? ItemType, string? ValidFlag);

/// <summary>
/// Unplanned receipt line files (MM-BR-209~211): UTF-8 CSV text, one "item code,qty,amount" per line, no heading, blank lines
/// ignored, at most 1 MB and 1,000 lines. The quantity is above 0 (MM-BR-201) and the amount 0 or more, 0 being a free receipt
/// (MM-BR-203). One wrong row and no row is added (MM-BR-210). The rows only fill the screen grid with the header warehouse;
/// saving follows the unplanned receipt save rules (MM-BR-211).
/// </summary>
public static class UnplannedReceiptLineFile
{
    /// <summary>The file is too large or has too many lines (MM-BR-209). Args: max bytes, max lines.</summary>
    public const string FileCode = "MM-E-209";

    /// <summary>Some rows cannot be used, so no row is added (MM-BR-210). Arg: number of error rows.</summary>
    public const string ErrorRowsCode = "MM-E-210";

    /// <summary>Reason: the row is not "item code,qty,amount" (MM-BR-209).</summary>
    public const string FormatReason = "FORMAT";

    /// <summary>Reason: the quantity is not a number above 0 (MM-BR-201).</summary>
    public const string QtyReason = "QTY";

    /// <summary>Reason: the amount is not a number of 0 or more (MM-BR-203).</summary>
    public const string AmountReason = "AMOUNT";

    /// <summary>Reason: no item with this code (MM-BR-202).</summary>
    public const string NotFoundReason = "NOT_FOUND";

    /// <summary>Reason: the item is not in use (MM-BR-202).</summary>
    public const string NotInUseReason = "NOT_IN_USE";

    /// <summary>Reason: the item keeps no stock, a Service (MM-BR-202, MM-BR-008).</summary>
    public const string NotStockReason = "NOT_STOCK";

    /// <summary>Column key of the item code.</summary>
    public const string ItemCdColumn = "itemCd";

    /// <summary>Column key of the quantity.</summary>
    public const string QtyColumn = "urQty";

    /// <summary>Column key of the amount.</summary>
    public const string AmountColumn = "urAmt";

    public const int MaxBytes = 1024 * 1024;
    public const int MaxLines = 1000;

    /// <summary>Reads the rows and the format, quantity and amount errors (MM-BR-209, MM-BR-201, MM-BR-203).</summary>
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
        foreach (var (raw, index) in lines.Select((l, i) => (l.Trim().TrimStart('﻿').Trim(), i + 1)))
        {
            if (raw.Length == 0)
            {
                continue;
            }
            var parts = raw.Split(',');
            if (parts.Length != 3)
            {
                errors.Add(new UnplannedReceiptFileError(index, null, raw, FormatReason));
                continue;
            }
            if (parts[0].Trim().Length == 0)
            {
                errors.Add(new UnplannedReceiptFileError(index, ItemCdColumn, parts[0].Trim(), FormatReason));
                continue;
            }
            if (!TryNumber(parts[1], out var qty) || qty <= 0)
            {
                errors.Add(new UnplannedReceiptFileError(index, QtyColumn, parts[1].Trim(), QtyReason));
                continue;
            }
            if (!TryNumber(parts[2], out var amount))
            {
                errors.Add(new UnplannedReceiptFileError(index, AmountColumn, parts[2].Trim(), AmountReason));
                continue;
            }
            rows.Add(new UnplannedReceiptFileRow(index, parts[0].Trim().ToUpperInvariant(), qty, amount));
        }
        return (rows, errors);
    }

    /// <summary>
    /// MM-BR-202: the reason a row's item cannot be received, or null when it can. The item must exist and be in use and keep
    /// stock: a Service is blocked; a Kit is taken and expands into its components when the receipt is saved (MM-BR-007).
    /// </summary>
    public static string? ItemReason(UnplannedReceiptFileItem? item)
    {
        if (item is null)
        {
            return NotFoundReason;
        }
        if (item.ValidFlag == Item.ValidFlagNo)
        {
            return NotInUseReason;
        }
        return item.ItemType == ItemStock.Service ? NotStockReason : null;
    }

    // Plain decimal numbers only: no sign, thousands separator or exponent, so "-1" and "1e3" are wrong values (MM-BR-209)
    private static bool TryNumber(string text, out decimal value) =>
        decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
}
