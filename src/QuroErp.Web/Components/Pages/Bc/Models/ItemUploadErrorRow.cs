using System.Globalization;
using QuroErp.Contracts.Bc.Items;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>
/// A row of the item file check grid (bc.item-upload.list, MM-BR-828): a wrong row of the file with its column, the value as read
/// and the reason in the user's language.
/// </summary>
public sealed class ItemUploadErrorRow
{
    /// <summary>The grid key: the place of the error in the check.</summary>
    public string Key { get; set; } = "";

    public int Row { get; set; }

    /// <summary>The column name as in the file's heading; null when the whole row is wrong.</summary>
    public string? Column { get; set; }

    public string? Value { get; set; }
    public string Reason { get; set; } = "";

    /// <summary>The row of an error; <paramref name="reason"/> turns its message code into the user's language.</summary>
    public static ItemUploadErrorRow From(ItemUploadErrorDto error, int index, Func<ItemUploadErrorDto, string> reason) => new()
    {
        Key = index.ToString(CultureInfo.InvariantCulture),
        Row = error.Row,
        Column = error.Column,
        Value = error.Value,
        Reason = reason(error),
    };
}
