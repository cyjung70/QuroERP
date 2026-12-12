using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Domain.Bc.Tax;

/// <summary>
/// VAT included or excluded in the document header (tax.md "VAT 포함·별도", BC-BR-549~553). Only KR companies use it; a US
/// document is always VAT excluded. Tax itself is still computed only by <see cref="ITaxCalculator"/>.
/// </summary>
public static class TaxIncludedRules
{
    /// <summary>A US company document sends taxIncluded = true (BC-BR-549). 400. No args.</summary>
    public const string UsCompanyCode = "BC-E-549";

    /// <summary>
    /// The VAT included flag of an invoice or supplier invoice changes after a receipt, payment or credit cleared it (BC-BR-551).
    /// 409. Arg: document number.
    /// </summary>
    public const string ClearedCode = "BC-E-551";

    /// <summary>A Credit Memo or Debit Memo sends another flag than its original document (BC-BR-553). 400. Arg: document number of the original.</summary>
    public const string OriginalCode = "BC-E-553";

    /// <summary>The original invoices of one return's Credit or Debit qty mix VAT included and excluded (BC-BR-556). 400. No args.</summary>
    public const string MixedOriginalsCode = "BC-E-556";

    /// <summary>BC-BR-549: only KR company documents may be VAT included.</summary>
    public static bool Allowed(string countryCode, bool taxIncluded) => !taxIncluded || countryCode == CountryProfiles.Kr;

    /// <summary>
    /// BC-BR-550: the flag of a new document. The earlier document's value wins (several earlier documents with different values
    /// give the company default), then the partner's value, then the company default. A US company is always false.
    /// </summary>
    /// <param name="earlier">Flags of the earlier documents the new one is made from (order → invoice, receipt → supplier invoice); empty when none.</param>
    /// <param name="partner">bc_customer or bc_vendor tax_included; null means not set.</param>
    /// <param name="companyDefault">bc_company.tax_included_default.</param>
    public static bool Default(string countryCode, IReadOnlyCollection<bool> earlier, bool? partner, bool companyDefault)
    {
        if (countryCode != CountryProfiles.Kr)
        {
            return false;
        }
        var distinct = earlier.Distinct().ToList();
        return distinct.Count switch
        {
            1 => distinct[0],
            > 1 => companyDefault,
            _ => partner ?? companyDefault,
        };
    }

    /// <summary>
    /// The flag a save stores: the sent value, or when none is sent the stored value of an existing document, else the default
    /// (BC-BR-550, BC-BR-551).
    /// </summary>
    public static bool Resolve(bool? sent, bool? stored, Func<bool> defaultValue) => sent ?? stored ?? defaultValue();

    /// <summary>
    /// BC-BR-551: an invoice or supplier invoice that a receipt, payment or credit cleared keeps its flag.
    /// </summary>
    /// <returns>True when the flag changes although the document is cleared: the API answers 409 BC-E-551.</returns>
    public static bool ChangeLocked(bool stored, bool taxIncluded, bool cleared) => cleared && stored != taxIncluded;

    /// <summary>
    /// BC-BR-553: a Credit Memo or Debit Memo takes its original document's flag.
    /// </summary>
    /// <returns>True when the request sends another value than the original's: the API answers 400 BC-E-553.</returns>
    public static bool DiffersFromOriginal(bool original, bool? sent) => sent is { } value && value != original;

    /// <summary>
    /// BC-BR-556: the memo a return makes has one flag, so every original invoice line it uses must have the same.
    /// </summary>
    /// <param name="originals">Flags of the original invoices of the Credit or Debit qty; lines that only reduce unbilled or unmatched qty are not given.</param>
    /// <returns>True when they differ: the API answers 400 BC-E-556 and saves nothing.</returns>
    public static bool Mixed(IEnumerable<bool> originals) => originals.Distinct().Skip(1).Any();

    /// <summary>
    /// BC-BR-552: price lists and standard prices are VAT excluded. On a VAT included document, a taxed line's default price is
    /// price × (1 + rate) rounded to the unit price decimals; zero-rated and exempt lines (rate 0) keep the price.
    /// </summary>
    /// <param name="rate">Tax rate of the line's tax code as a percentage (10 = 10%).</param>
    /// <param name="priceDecimals">Unit price decimals of the module and currency (BC-BR-429).</param>
    public static decimal DefaultPrice(decimal price, decimal rate, bool taxIncluded, int priceDecimals, RoundingMode mode = RoundingMode.HalfUp) =>
        taxIncluded && rate != 0m ? Rounding.Round(price * (1m + rate / 100m), priceDecimals, mode) : price;
}
