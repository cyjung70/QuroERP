using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>A row of the customer list grid (sd.report-customer-list.list, SD-BR-813): a customer with its AR balance.</summary>
public sealed class CustomerListRow
{
    /// <summary>The grid key: the customer id.</summary>
    public string Key { get; set; } = "";

    public long CustomerId { get; set; }
    public string CName { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal AmtDue { get; set; }
    public string? Contact { get; set; }
    public string? Phone1 { get; set; }
    public string? Phone2 { get; set; }
    public string? FaxNo { get; set; }
    public string? Addr1 { get; set; }
    public string? Addr2 { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? ZipCode { get; set; }
    public string? Rep { get; set; }

    public static CustomerListRow From(CustomerListRowDto row) => new()
    {
        Key = row.CustomerId.ToString(CultureInfo.InvariantCulture),
        CustomerId = row.CustomerId,
        CName = row.CName,
        CurrencyCode = row.CurrencyCode,
        AmtDue = row.AmtDue,
        Contact = row.Contact,
        Phone1 = row.Phone1,
        Phone2 = row.Phone2,
        FaxNo = row.FaxNo,
        Addr1 = row.Addr1,
        Addr2 = row.Addr2,
        City = row.City,
        State = row.State,
        ZipCode = row.ZipCode,
        Rep = row.Rep,
    };
}

/// <summary>The customer list grid: the amount with the most decimals of the currencies in use, since one grid shows every currency (BC-BR-421).</summary>
public static class CustomerListGrid
{
    public static GridDef Adjust(GridDef grid, int amountDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => c.Id == "amtDue" ? c with { Fmt = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture) } : c),
        ],
    };
}
