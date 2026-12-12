using System.Globalization;
using QuroErp.Contracts.Mm.Vendors;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// A row of the vendor file check grid (mm.vendor-upload.list, MM-BR-862): a wrong row of the file with its column, the value as
/// read and the reason in the user's language. Column and value are empty when the error is not about one cell.
/// </summary>
public sealed class VendorUploadErrorRow
{
    /// <summary>The grid key: the place of the error in the check, since one file row can have several errors.</summary>
    public string Key { get; set; } = "";

    public int Row { get; set; }
    public string? Column { get; set; }
    public string? Value { get; set; }
    public string Reason { get; set; } = "";

    /// <summary>The row of an error; <paramref name="reason"/> turns its message code and args into the user's language.</summary>
    public static VendorUploadErrorRow From(VendorUploadErrorDto error, int index, Func<VendorUploadErrorDto, string> reason) => new()
    {
        Key = index.ToString(CultureInfo.InvariantCulture),
        Row = error.Row,
        Column = error.Column,
        Value = error.Value,
        Reason = reason(error),
    };
}
