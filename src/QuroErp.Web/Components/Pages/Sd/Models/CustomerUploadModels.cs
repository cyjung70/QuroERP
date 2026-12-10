using System.Globalization;
using QuroErp.Contracts.Sd.Customers;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// A row of the customer file check grid (sd.customer-upload.list, SD-BR-317): a wrong row of the file with its column, the value as
/// read and the reason in the user's language.
/// </summary>
public sealed class CustomerUploadErrorRow
{
    /// <summary>The grid key: the place of the error in the check, since one file row can have several errors.</summary>
    public string Key { get; set; } = "";

    public int Row { get; set; }
    public string Column { get; set; } = "";
    public string? Value { get; set; }
    public string Reason { get; set; } = "";

    /// <summary>The row of an error; <paramref name="reason"/> turns its message code and args into the user's language.</summary>
    public static CustomerUploadErrorRow From(CustomerUploadErrorDto error, int index, Func<CustomerUploadErrorDto, string> reason) => new()
    {
        Key = index.ToString(CultureInfo.InvariantCulture),
        Row = error.Row,
        Column = error.Column,
        Value = error.Value,
        Reason = reason(error),
    };
}
