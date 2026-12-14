using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Common.Home;

/// <summary>
/// A supplier invoice waiting for payment (status OP or PA) as the home AP card reads it: total and balance in the document
/// currency and the total in the base currency as stored.
/// </summary>
public sealed record HomeOpenInvoice(decimal TotAmt, decimal TotBaseAmt, decimal BalAmt);

/// <summary>The rules of the home summary (app-shell.md 7.1): its period and its base currency amounts.</summary>
public static class HomeSummaryRules
{
    /// <summary>The first day of the month of <paramref name="today"/> (the company's today) to today.</summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly today) => (new DateOnly(today.Year, today.Month, 1), today);

    /// <summary>An amount in the base currency, rounded to the base currency decimals (BC-BR-421).</summary>
    /// <exception cref="DomainException">BC-E-412 when the base currency is not in the currency master.</exception>
    public static decimal BaseAmount(decimal amount, string baseCurrencyCode, IAmountRounder rounder) =>
        rounder.Round(amount, baseCurrencyCode);

    /// <summary>
    /// The balances of the invoices in the base currency: each balance at the share of the stored base total
    /// (total base × balance ÷ total), rounded per invoice to the base currency decimals, as the AP aging report does, then added.
    /// </summary>
    /// <exception cref="DomainException">BC-E-412 when the base currency is not in the currency master.</exception>
    public static decimal OpenInvoiceBaseAmount(IEnumerable<HomeOpenInvoice> invoices, string baseCurrencyCode, IAmountRounder rounder) =>
        BaseAmount(
            invoices.Sum(i => i.TotAmt == 0 ? 0 : rounder.Round(i.TotBaseAmt * i.BalAmt / i.TotAmt, baseCurrencyCode)),
            baseCurrencyCode, rounder);
}
