using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Mm.SupplierInvoices;

namespace QuroErp.Domain.Mm.Reports;

/// <summary>
/// A VAT line of a supplier invoice or Debit Memo, not void, in the period: what the KR purchase VAT report reads (MM-BR-982).
/// Amounts are in the document currency as stored; ExchangeRate is the document rate to the base currency. The business place is
/// the document's (BC-BR-320) and the vendor's registration number is the one printed on its tax invoice.
/// </summary>
public sealed record VatPurchaseLine(
    long InvoiceId, string Type, long BusinessPlaceId, string BusinessPlaceName, string? BusinessPlaceRegNo, long VendorId,
    string VName, string? VendorRegNo, decimal ExchangeRate, string TaxKind, decimal SupplyAmt, decimal TaxAmt, bool Deductible)
{
    public bool IsDebitMemo => Type == SupplierInvoiceType.DebitMemo;
}

/// <summary>Supply amount and tax of a tax kind, the tax split into deductible and non-deductible (MM-BR-982).</summary>
public sealed record VatPurchaseAmounts(decimal SupplyAmt, decimal TaxAmt, decimal DeductibleTaxAmt, decimal NonDeductibleTaxAmt)
{
    public static VatPurchaseAmounts Zero { get; } = new(0, 0, 0, 0);

    public VatPurchaseAmounts Add(VatPurchaseAmounts o) =>
        new(SupplyAmt + o.SupplyAmt, TaxAmt + o.TaxAmt, DeductibleTaxAmt + o.DeductibleTaxAmt, NonDeductibleTaxAmt + o.NonDeductibleTaxAmt);
}

/// <summary>A business place and tax kind (taxable, zero rate, exempt) with its amounts in the base currency.</summary>
public sealed record VatPurchaseKindRow(
    long BusinessPlaceId, string BusinessPlaceName, string? BusinessRegNo, string TaxKind, VatPurchaseAmounts Amounts);

/// <summary>
/// A vendor's tax invoices of a business place: the number of documents, supply amount and tax in the base currency (MM-BR-982).
/// </summary>
public sealed record VatPurchaseVendorRow(
    long BusinessPlaceId, string BusinessPlaceName, long VendorId, string? BusinessRegNo, string VName, int InvoiceCount,
    decimal SupplyAmt, decimal TaxAmt);

/// <summary>The report: the tax kind rows with their total, and the vendor rows with their total.</summary>
public sealed record VatPurchaseResult(
    IReadOnlyList<VatPurchaseKindRow> Kinds, VatPurchaseAmounts KindTotal, IReadOnlyList<VatPurchaseVendorRow> Vendors,
    int VendorInvoiceCount, decimal VendorSupplyAmt, decimal VendorTaxAmt);

/// <summary>KR purchase VAT report (MM-UC-029, MM-BR-982).</summary>
public static class VatPurchaseReport
{
    /// <summary>The tax kinds of the report, in the order shown: taxable, zero rate, exempt.</summary>
    public static IReadOnlyList<string> Kinds { get; } = [TaxKind.VatStandard, TaxKind.VatZero, TaxKind.VatExempt];

    /// <summary>The tax kinds that come with a tax invoice (exempt purchases come with a plain invoice).</summary>
    public static IReadOnlyList<string> TaxInvoiceKinds { get; } = [TaxKind.VatStandard, TaxKind.VatZero];

    /// <summary>
    /// MM-BR-982: the invoice date period, by default the quarter of today. A missing start is the start of the quarter of the end
    /// (or today), a missing end the end of the quarter of the start (or today).
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today) =>
        (from ?? QuarterStart(to ?? today), to ?? QuarterStart(from ?? today).AddMonths(3).AddDays(-1));

    /// <summary>The first day of the quarter of the date.</summary>
    public static DateOnly QuarterStart(DateOnly date) => new(date.Year, ((date.Month - 1) / 3 * 3) + 1, 1);

    /// <summary>
    /// MM-BR-982: per business place and tax kind the supply amount and tax, the tax split by the line's deduction; per business
    /// place and vendor the tax invoices (taxable and zero rate). Each line is converted to the base currency with its document
    /// rate and rounded to the base currency. A Debit Memo counts negative. Lines of other tax kinds are left out.
    /// </summary>
    public static VatPurchaseResult Build(IEnumerable<VatPurchaseLine> lines, string baseCurrencyCode, IAmountRounder rounder)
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
            .SelectMany(p => Kinds.Select(kind => new VatPurchaseKindRow(
                p.BusinessPlaceId, p.BusinessPlaceName, p.BusinessPlaceRegNo, kind,
                Sum(based.Where(b => b.Line.BusinessPlaceId == p.BusinessPlaceId && b.Line.TaxKind == kind)
                    .Select(b => new VatPurchaseAmounts(
                        b.Supply, b.Tax, b.Line.Deductible ? b.Tax : 0, b.Line.Deductible ? 0 : b.Tax))))))
            .ToList();

        var invoiced = based.Where(b => TaxInvoiceKinds.Contains(b.Line.TaxKind)).ToList();
        var vendors = invoiced
            .GroupBy(b => (b.Line.BusinessPlaceId, b.Line.VendorId))
            .Select(g => new VatPurchaseVendorRow(
                g.Key.BusinessPlaceId, g.First().Line.BusinessPlaceName, g.Key.VendorId, g.First().Line.VendorRegNo,
                g.First().Line.VName, g.Select(b => b.Line.InvoiceId).Distinct().Count(), g.Sum(b => b.Supply), g.Sum(b => b.Tax)))
            .OrderBy(v => v.BusinessPlaceName, StringComparer.Ordinal)
            .ThenBy(v => v.BusinessPlaceId)
            .ThenBy(v => v.VName, StringComparer.Ordinal)
            .ThenBy(v => v.VendorId)
            .ToList();

        return new(
            kinds, Sum(kinds.Select(k => k.Amounts)), vendors, vendors.Sum(v => v.InvoiceCount), vendors.Sum(v => v.SupplyAmt),
            vendors.Sum(v => v.TaxAmt));
    }

    // A Debit Memo lowers the purchases whatever the sign it was stored with (MM-BR-982)
    private static decimal Base(VatPurchaseLine line, decimal amount, string baseCurrencyCode, IAmountRounder rounder)
    {
        var signed = line.IsDebitMemo ? -Math.Abs(amount) : amount;
        return ExchangeRate.BaseAmount(signed, line.ExchangeRate, baseCurrencyCode, rounder);
    }

    private static VatPurchaseAmounts Sum(IEnumerable<VatPurchaseAmounts> amounts) =>
        amounts.Aggregate(VatPurchaseAmounts.Zero, (a, b) => a.Add(b));
}
