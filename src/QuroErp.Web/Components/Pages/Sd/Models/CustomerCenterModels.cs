using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>A row of the customer center grid (sd.report-customer-center.list, SD-BR-812): a customer with its AR balance.</summary>
public sealed class CustomerCenterRow
{
    /// <summary>The grid key: the customer id.</summary>
    public string Key { get; set; } = "";

    public long CustomerId { get; set; }
    public string CName { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal AmtDue { get; set; }
    public string? Phone1 { get; set; }
    public string? Phone2 { get; set; }
    public string? Rep { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? ZipCode { get; set; }
    public string? FaxNo { get; set; }
    public string? Contact { get; set; }

    public static CustomerCenterRow From(CustomerCenterRowDto row) => new()
    {
        Key = row.CustomerId.ToString(CultureInfo.InvariantCulture),
        CustomerId = row.CustomerId,
        CName = row.CName,
        CurrencyCode = row.CurrencyCode,
        AmtDue = row.AmtDue,
        Phone1 = row.Phone1,
        Phone2 = row.Phone2,
        Rep = row.Rep,
        Address = row.Address,
        City = row.City,
        State = row.State,
        ZipCode = row.ZipCode,
        FaxNo = row.FaxNo,
        Contact = row.Contact,
    };
}

/// <summary>The customer center grid: the amount with the most decimals of the currencies in use, since one grid shows every currency (BC-BR-421).</summary>
public static class CustomerCenterGrid
{
    public static GridDef Adjust(GridDef grid, int amountDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => c.Id == "amtDue" ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) } : c),
        ],
    };
}
