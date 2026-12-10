using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Sd.Customers;
using QuroErp.Domain.Sd.SalesInvoices;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// A VAT line of a sales invoice or Credit Memo, not void, in the period: what the KR sales VAT report reads (SD-BR-983, SD-BR-984).
/// Amounts are in the document currency as stored; ExchangeRate is the document rate to the base currency. The business place is
/// the document's (BC-BR-320); the customer's party type, registration number and representative are the ones its tax invoice
/// prints (SD-BR-134). ItemName is the line's item as written on the line.
/// </summary>
public sealed record VatSalesLine(
    long InvoiceId, string? Type, string DnNo, DateOnly DnDt, long BusinessPlaceId, string BusinessPlaceName, string? BusinessPlaceRegNo,
    long CustomerId, string CName, string? TaxPartyType, string? CustomerRegNo, string? CeoName, decimal ExchangeRate, string TaxKind,
    string? ItemName, decimal SupplyAmt, decimal TaxAmt)
{
    public bool IsCreditMemo => Type == SalesInvoiceTypes.CreditMemo;

    /// <summary>The customer is a business (SD-BR-134): its taxable and zero rate sales come with a tax invoice.</summary>
    public bool IsBusiness => string.Equals(TaxPartyType?.Trim(), Customer.PartyBusiness, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Supply amount and tax of a tax kind, with the part sold to businesses (tax invoice) and the part sold to individuals (SD-BR-983).
/// </summary>
public sealed record VatSalesAmounts(
    decimal SupplyAmt, decimal TaxAmt, decimal BusinessSupplyAmt, decimal BusinessTaxAmt, decimal IndividualSupplyAmt, decimal IndividualTaxAmt)
{
    public static VatSalesAmounts Zero { get; } = new(0, 0, 0, 0, 0, 0);

    public VatSalesAmounts Add(VatSalesAmounts o) => new(
        SupplyAmt + o.SupplyAmt, TaxAmt + o.TaxAmt, BusinessSupplyAmt + o.BusinessSupplyAmt, BusinessTaxAmt + o.BusinessTaxAmt,
        IndividualSupplyAmt + o.IndividualSupplyAmt, IndividualTaxAmt + o.IndividualTaxAmt);
}

/// <summary>A business place and tax kind (taxable, zero rate, exempt) with its amounts in the base currency.</summary>
public sealed record VatSalesKindRow(long BusinessPlaceId, string BusinessPlaceName, string? BusinessRegNo, string TaxKind, VatSalesAmounts Amounts);

/// <summary>
/// A business customer's tax invoices of a business place: the number of documents, supply amount and tax in the base currency
/// (SD-BR-983).
/// </summary>
public sealed record VatSalesCustomerRow(
    long BusinessPlaceId, string BusinessPlaceName, long CustomerId, string? BusinessRegNo, string CName, int InvoiceCount,
    decimal SupplyAmt, decimal TaxAmt);

/// <summary>
/// A tax invoice (SD-BR-984): a business customer's invoice or Credit Memo with its taxable and zero rate lines, the amounts in the
/// base currency (a Credit Memo negative). ItemName is the first line's item and OtherItemCount the number of the other lines.
/// </summary>
public sealed record VatSalesTaxInvoice(
    long InvoiceId, DateOnly DnDt, string DnNo, long BusinessPlaceId, string BusinessPlaceName, long CustomerId, string? BusinessRegNo,
    string CName, string? CeoName, decimal SupplyAmt, decimal TaxAmt, string? ItemName, int OtherItemCount);

/// <summary>The report: the tax kind rows with their total, the customer rows with their total, and the tax invoices.</summary>
public sealed record VatSalesResult(
    IReadOnlyList<VatSalesKindRow> Kinds, VatSalesAmounts KindTotal, IReadOnlyList<VatSalesCustomerRow> Customers,
    int CustomerInvoiceCount, decimal CustomerSupplyAmt, decimal CustomerTaxAmt, IReadOnlyList<VatSalesTaxInvoice> TaxInvoices);

/// <summary>KR sales VAT report (SD-UC-050, SD-BR-983, SD-BR-984).</summary>
public static class VatSalesReport
{
    /// <summary>The tax kinds of the report, in the order shown: taxable, zero rate, exempt.</summary>
    public static IReadOnlyList<string> Kinds { get; } = [TaxKind.VatStandard, TaxKind.VatZero, TaxKind.VatExempt];

    /// <summary>The tax kinds that come with a tax invoice when sold to a business (SD-BR-134); exempt sales do not.</summary>
    public static IReadOnlyList<string> TaxInvoiceKinds { get; } = [TaxKind.VatStandard, TaxKind.VatZero];

    /// <summary>
    /// SD-BR-983: the invoice date period, by default the quarter of today. A missing start is the start of the quarter of the end
    /// (or today), a missing end the end of the quarter of the start (or today).
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today) =>
        (from ?? QuarterStart(to ?? today), to ?? QuarterStart(from ?? today).AddMonths(3).AddDays(-1));

    /// <summary>The first day of the quarter of the date.</summary>
    public static DateOnly QuarterStart(DateOnly date) => new(date.Year, ((date.Month - 1) / 3 * 3) + 1, 1);

    /// <summary>
    /// SD-BR-983: per business place and tax kind the supply amount and tax, split into sales to businesses and to individuals; per
    /// business place and business customer the tax invoices (taxable and zero rate). SD-BR-984: a tax invoice per business
    /// customer document with taxable or zero rate lines. Each line is converted to the base currency with its document rate and
    /// rounded to the base currency. A Credit Memo counts negative. Lines of other tax kinds are left out.
    /// </summary>
    public static VatSalesResult Build(IEnumerable<VatSalesLine> lines, string baseCurrencyCode, IAmountRounder rounder)
    {
        var based = lines
            .Where(l => Kinds.Contains(l.TaxKind))
            .Select(l => (Line: l, Supply: Base(l, l.SupplyAmt, baseCurrencyCode, rounder), Tax: Base(l, l.TaxAmt, baseCurrencyCode, rounder)))
            .ToList();

        var places = based
            .GroupBy(b => b.Line.BusinessPlaceId)
            .Select(g => g.First().Line)
            .OrderBy(l => l.BusinessPlaceName, StringComparer.Ordinal)
            .ThenBy(l => l.BusinessPlaceId)
            .ToList();
        var kinds = places
            .SelectMany(p => Kinds.Select(kind => new VatSalesKindRow(
                p.BusinessPlaceId, p.BusinessPlaceName, p.BusinessPlaceRegNo, kind,
                Sum(based.Where(b => b.Line.BusinessPlaceId == p.BusinessPlaceId && b.Line.TaxKind == kind)
                    .Select(b => b.Line.IsBusiness
                        ? new VatSalesAmounts(b.Supply, b.Tax, b.Supply, b.Tax, 0, 0)
                        : new VatSalesAmounts(b.Supply, b.Tax, 0, 0, b.Supply, b.Tax))))))
            .ToList();

        var invoiced = based.Where(b => b.Line.IsBusiness && TaxInvoiceKinds.Contains(b.Line.TaxKind)).ToList();
        var customers = invoiced
            .GroupBy(b => (b.Line.BusinessPlaceId, b.Line.CustomerId))
            .Select(g => new VatSalesCustomerRow(
                g.Key.BusinessPlaceId, g.First().Line.BusinessPlaceName, g.Key.CustomerId, g.First().Line.CustomerRegNo,
                g.First().Line.CName, g.Select(b => b.Line.InvoiceId).Distinct().Count(), g.Sum(b => b.Supply), g.Sum(b => b.Tax)))
            .OrderBy(c => c.BusinessPlaceName, StringComparer.Ordinal)
            .ThenBy(c => c.BusinessPlaceId)
            .ThenBy(c => c.CName, StringComparer.Ordinal)
            .ThenBy(c => c.CustomerId)
            .ToList();

        var taxInvoices = invoiced
            .GroupBy(b => b.Line.InvoiceId)
            .Select(g =>
            {
                var first = g.First().Line;
                return new VatSalesTaxInvoice(
                    first.InvoiceId, first.DnDt, first.DnNo, first.BusinessPlaceId, first.BusinessPlaceName, first.CustomerId,
                    first.CustomerRegNo, first.CName, first.CeoName, g.Sum(b => b.Supply), g.Sum(b => b.Tax),
                    string.IsNullOrWhiteSpace(first.ItemName) ? null : first.ItemName.Trim(), g.Count() - 1);
            })
            .OrderBy(t => t.DnDt)
            .ThenBy(t => t.DnNo, StringComparer.Ordinal)
            .ThenBy(t => t.InvoiceId)
            .ToList();

        return new(
            kinds, Sum(kinds.Select(k => k.Amounts)), customers, customers.Sum(c => c.InvoiceCount), customers.Sum(c => c.SupplyAmt),
            customers.Sum(c => c.TaxAmt), taxInvoices);
    }

    // A Credit Memo lowers the sales whatever the sign it was stored with (SD-BR-983)
    private static decimal Base(VatSalesLine line, decimal amount, string baseCurrencyCode, IAmountRounder rounder)
    {
        var signed = line.IsCreditMemo ? -Math.Abs(amount) : amount;
        return ExchangeRate.BaseAmount(signed, line.ExchangeRate, baseCurrencyCode, rounder);
    }

    private static VatSalesAmounts Sum(IEnumerable<VatSalesAmounts> amounts) => amounts.Aggregate(VatSalesAmounts.Zero, (a, b) => a.Add(b));
}
