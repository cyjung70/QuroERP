using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.SalesInvoices;

namespace QuroErp.Domain.Sd.Reports;

/// <summary>
/// A Sales Tax line (taxable or exempt) of an invoice or Credit Memo, not void, in the period: what the US Sales Tax report reads
/// (SD-BR-982). Amounts are in the document currency as stored; ExchangeRate is the document rate to the base currency. The tax
/// area is the line tax code's; TaxAreaStateCode is that area's state and ShipState the document's ship-to state (BC-BR-525).
/// </summary>
public sealed record SalesTaxLine(
    long InvoiceId, string? Type, string TaxKind, long? TaxAreaId, string? TaxAreaCode, string? TaxAreaName, string? TaxAreaStateCode,
    string? ShipState, string? TaxExemptionCertNo, decimal ExchangeRate, decimal SupplyAmt, decimal TaxAmt)
{
    public bool IsCreditMemo => Type == SalesInvoiceTypes.CreditMemo;

    public bool IsExempt => TaxKind == Bc.Tax.TaxKind.SalesTaxExempt;

    /// <summary>The state the line is reported in: its tax area's, else the document's ship-to state (an exempt line has no area).</summary>
    public string StateCode => (string.IsNullOrWhiteSpace(TaxAreaStateCode) ? ShipState : TaxAreaStateCode)?.Trim().ToUpperInvariant() ?? "";

    /// <summary>The exemption certificate the line was exempted by (BC-BR-525); a taxable line has none.</summary>
    public string? CertNo => IsExempt && !string.IsNullOrWhiteSpace(TaxExemptionCertNo) ? TaxExemptionCertNo.Trim() : null;
}

/// <summary>A row of the report: state, tax area and certificate number with the taxable sales, exempt sales and tax in the base currency.</summary>
public sealed record SalesTaxRow(
    string StateCode, long? TaxAreaId, string? TaxAreaCode, string? TaxAreaName, string? TaxExemptionCertNo, decimal TaxableAmt,
    decimal ExemptAmt, decimal TaxAmt);

/// <summary>US Sales Tax report (SD-UC-049, SD-BR-982, SD-BR-981).</summary>
public static class SalesTaxReport
{
    /// <summary>The tax kinds of the report: US taxable and exempt.</summary>
    public static IReadOnlyList<string> Kinds { get; } = [TaxKind.SalesTax, TaxKind.SalesTaxExempt];

    /// <summary>
    /// The invoice date period. Both dates are asked for on the screen; without them the API reads the first day of the month of
    /// the end to the end, the end being today when missing.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? today;
        return (from ?? new DateOnly(end.Year, end.Month, 1), end);
    }

    /// <summary>
    /// SD-BR-982, SD-BR-981: per state, tax area and (for exempt sales) exemption certificate number the taxable sales, exempt sales
    /// and tax. Each line is converted to the base currency with its document rate and rounded to the base currency; an invoice
    /// counts positive and a Credit Memo negative whatever the sign it was stored with. A state or tax area condition keeps the rows
    /// of that state or tax area; lines of other tax kinds are left out. Rows are in state, tax area code and certificate order.
    /// </summary>
    public static IReadOnlyList<SalesTaxRow> Build(
        IEnumerable<SalesTaxLine> lines, string? stateCode, long? taxAreaId, string baseCurrencyCode, IAmountRounder rounder)
    {
        var state = string.IsNullOrWhiteSpace(stateCode) ? null : stateCode.Trim().ToUpperInvariant();
        return [.. lines
            .Where(l => Kinds.Contains(l.TaxKind))
            .Where(l => state is null || l.StateCode == state)
            .Where(l => taxAreaId is null || l.TaxAreaId == taxAreaId)
            .GroupBy(l => (l.StateCode, l.TaxAreaId, l.CertNo))
            .Select(g =>
            {
                var first = g.First();
                return new SalesTaxRow(
                    g.Key.StateCode, g.Key.TaxAreaId, first.TaxAreaCode, first.TaxAreaName, g.Key.CertNo,
                    g.Where(l => !l.IsExempt).Sum(l => Base(l, l.SupplyAmt, baseCurrencyCode, rounder)),
                    g.Where(l => l.IsExempt).Sum(l => Base(l, l.SupplyAmt, baseCurrencyCode, rounder)),
                    g.Sum(l => Base(l, l.TaxAmt, baseCurrencyCode, rounder)));
            })
            .OrderBy(r => r.StateCode, StringComparer.Ordinal)
            .ThenBy(r => r.TaxAreaCode ?? "", StringComparer.Ordinal)
            .ThenBy(r => r.TaxAreaId)
            .ThenBy(r => r.TaxExemptionCertNo ?? "", StringComparer.Ordinal)];
    }

    // A Credit Memo lowers the sales whatever the sign it was stored with (SD-BR-982, SD-BR-215)
    private static decimal Base(SalesTaxLine line, decimal amount, string baseCurrencyCode, IAmountRounder rounder)
    {
        var signed = line.IsCreditMemo ? -Math.Abs(amount) : amount;
        return ExchangeRate.BaseAmount(signed, line.ExchangeRate, baseCurrencyCode, rounder, RoundingMode.HalfUp);
    }
}
