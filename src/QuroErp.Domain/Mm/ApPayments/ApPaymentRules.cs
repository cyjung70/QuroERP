using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.SupplierInvoices;

namespace QuroErp.Domain.Mm.ApPayments;

/// <summary>
/// Header fields of a payment (MM-BR-952, MM-BR-958, MM-BR-964): the vendor, payment date, payment method, document currency and
/// rate, reference number, payment amount and remarks. Amounts are already rounded to the currency decimals (BC-BR-421).
/// </summary>
public sealed record ApPaymentHeader(
    long VendorId, DateOnly ClsDt, string? PayMethod, string CurrencyCode, decimal ExchangeRate, string? RefNo, decimal PayAmt,
    string? Remarks);

/// <summary>
/// A supplier invoice or Debit Memo as a payment reads it while the invoice row is locked (MM-BR-953, MM-BR-955). A Debit Memo
/// has a negative total and balance.
/// </summary>
public sealed record PaymentInvoice(
    long Id, string InvoiceNo, string Type, string Status, long VendorId, string CurrencyCode, decimal ExchangeRate, decimal TotAmt,
    decimal ClsAmt, decimal BalAmt, string ConfirmStatus = DocumentConfirmStatus.Confirmed);

/// <summary>A saved payment line (mm_ap_clear). Saved lines never change; to change one, delete it and add it again (MM-BR-956).</summary>
public sealed record StoredApClear(long Id, int Seq, long SupplierInvoiceId, decimal ClsAmt);

/// <summary>A line of a save request: a saved line with its Id, or a new line without one.</summary>
public sealed record ApClearInput(long? Id, long SupplierInvoiceId, decimal ClsAmt);

/// <summary>
/// A line with the values the server computed: seq (MM-BR-963) and the exchange difference in base currency (MM-BR-965). Id is
/// null for a new line.
/// </summary>
public sealed record ApClear(long? Id, int Seq, long SupplierInvoiceId, decimal ClsAmt, decimal FxDiffBaseAmt);

/// <summary>The new paid amount, balance and status of an invoice a save changes (MM-BR-955, MM-BR-761).</summary>
public sealed record InvoicePayment(long SupplierInvoiceId, decimal ClsAmt, decimal BalAmt, string Status);

/// <summary>What a checked save writes: the lines to keep and add, the invoices to change and the total (MM-BR-957).</summary>
public sealed record ApPaymentCalculation(IReadOnlyList<ApClear> Lines, IReadOnlyList<InvoicePayment> Invoices, decimal TotalAmt);

/// <summary>
/// AP payment rules checked on the server before save (MM-UC-020, docs/business-rules/MM/ap-payment.md). A payment clears
/// supplier invoices and Debit Memos of one vendor in one currency; the invoice rows are locked by the caller.
/// </summary>
public static class ApPaymentRules
{
    /// <summary>The code Major of the payment method (MM-BR-952).</summary>
    public const string PaymentMethodMajor = "AP_PAYMENT_METHOD";

    /// <summary>The payment method a new payment starts with on the screen (ap-payment.md "화면 항목" 8).</summary>
    public const string DefaultPaymentMethod = "WIRE_TRANSFER";

    /// <summary>The vendor, payment date or payment method is missing, or the method is not in use (MM-BR-952). Arg: field.</summary>
    public const string RequiredCode = "MM-E-952";

    /// <summary>
    /// The line's invoice is of another vendor, void, has no balance, or is on the payment twice (MM-BR-953). Arg: invoice number.
    /// </summary>
    public const string InvoiceCode = "MM-E-953";

    /// <summary>A line amount of 0 or with the other sign than the invoice balance (MM-BR-954). Args: invoice number, amount.</summary>
    public const string AmountCode = "MM-E-954";

    /// <summary>The line would turn the invoice balance past 0 (MM-BR-955). Args: invoice number, balance.</summary>
    public const string BalanceCode = "MM-E-955";

    /// <summary>A saved line was changed (MM-BR-956). Arg: invoice number, or the line id when its invoice is unknown.</summary>
    public const string SavedLineCode = "MM-E-956";

    /// <summary>The payment total is below 0 (MM-BR-957). Arg: total.</summary>
    public const string TotalCode = "MM-E-957";

    /// <summary>The payment amount is below 0 or below the payment total (MM-BR-958). Args: payment amount, total.</summary>
    public const string PayAmtCode = "MM-E-958";

    /// <summary>
    /// The line's invoice is in another currency, or the currency changed while lines are saved (MM-BR-964). Args: invoice number
    /// (empty for the header), payment currency.
    /// </summary>
    public const string CurrencyMismatchCode = "MM-E-964";

    /// <summary>The vendor of a saved payment changed (MM-BR-966). Arg: payment number.</summary>
    public const string VendorLockedCode = "MM-E-966";

    /// <summary>The vendor or an invoice does not exist in the company. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    /// <summary>MM-BR-951: CP + yymm of the payment date + 6 digits.</summary>
    public static DocumentNumberFormat NumberFormat => DocumentNumberFormat.ApPayment;

    /// <summary>MM-BR-952, MM-BR-964, BC-BR-412: required header fields and the rate (above 0, 1 for the base currency).</summary>
    /// <param name="payMethodInUse">The payment method is an in-use AP_PAYMENT_METHOD code.</param>
    /// <exception cref="DomainException">MM-E-952; SD-E-907 for a bad rate; BC-E-423 for more than 10 rate decimals.</exception>
    public static void CheckHeader(ApPaymentHeader header, bool payMethodInUse, string baseCurrencyCode)
    {
        if (header.VendorId <= 0)
        {
            throw new DomainException(RequiredCode, "vendorId");
        }
        if (header.ClsDt == default)
        {
            throw new DomainException(RequiredCode, "clsDt");
        }
        if (string.IsNullOrWhiteSpace(header.PayMethod) || !payMethodInUse)
        {
            throw new DomainException(RequiredCode, "payMethod");
        }
        if (header.ExchangeRate <= 0 || (header.CurrencyCode == baseCurrencyCode && header.ExchangeRate != ExchangeRate.BaseCurrencyRate))
        {
            throw new DomainException(
                ExchangeRateRules.InvalidCode, header.ClsDt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                header.CurrencyCode);
        }
        ExchangeRate.EnsureDecimals(header.ExchangeRate, "exchangeRate");
    }

    /// <summary>MM-BR-966, MM-BR-964: a saved payment keeps its vendor, and its currency while it has lines.</summary>
    /// <exception cref="DomainException">MM-E-966, MM-E-964.</exception>
    public static void EnsureHeaderChange(string paymentNo, long storedVendorId, string storedCurrencyCode, bool hasSavedLines, ApPaymentHeader header)
    {
        if (header.VendorId != storedVendorId)
        {
            throw new DomainException(VendorLockedCode, paymentNo);
        }
        if (hasSavedLines && header.CurrencyCode != storedCurrencyCode)
        {
            throw new DomainException(CurrencyMismatchCode, "", storedCurrencyCode);
        }
    }

    /// <summary>
    /// Checks the lines and computes what the save writes. Saved lines come back unchanged (MM-BR-956) and the ones left out are
    /// deleted, giving their amount back to the invoice (MM-BR-955, MM-BR-959). A new line must name an invoice of the vendor in
    /// the payment currency that is not void and has a balance, once per payment (MM-BR-953, MM-BR-964), with an amount that is
    /// not 0 and has the balance's sign (MM-BR-954) and does not turn the balance past 0 (MM-BR-955). The total is the sum of the
    /// lines, not below 0 and not above the payment amount (MM-BR-957, MM-BR-958). Every line gets its exchange difference at the
    /// payment rate (MM-BR-965).
    /// </summary>
    /// <param name="stored">The payment's saved lines (empty for a new payment).</param>
    /// <param name="invoices">Every invoice of the saved and new lines, locked.</param>
    /// <exception cref="DomainException">MM-E-953, 954, 955, 956, 957, 958, 964, Common-E-006; BC-E-412.</exception>
    public static ApPaymentCalculation Calculate(
        ApPaymentHeader header, IReadOnlyList<StoredApClear> stored, IReadOnlyList<ApClearInput> lines,
        IReadOnlyDictionary<long, PaymentInvoice> invoices, string baseCurrencyCode, IAmountRounder rounder)
    {
        var storedById = stored.ToDictionary(l => l.Id);
        var kept = new List<StoredApClear>();
        foreach (var line in lines.Where(l => l.Id is not null))
        {
            var saved = storedById.GetValueOrDefault(line.Id!.Value)
                ?? throw new DomainException(SavedLineCode, line.Id.Value);
            if (line.SupplierInvoiceId != saved.SupplierInvoiceId || line.ClsAmt != saved.ClsAmt)
            {
                throw new DomainException(SavedLineCode, InvoiceNo(invoices, saved.SupplierInvoiceId));
            }
            kept.Add(saved);
        }
        var keptIds = kept.Select(l => l.Id).ToHashSet();
        var deleted = stored.Where(l => !keptIds.Contains(l.Id)).ToList();
        var added = lines.Where(l => l.Id is null).ToList();

        // MM-BR-953: an invoice once per payment
        var onPayment = new HashSet<long>(kept.Select(l => l.SupplierInvoiceId));
        foreach (var line in added)
        {
            if (!onPayment.Add(line.SupplierInvoiceId))
            {
                throw new DomainException(InvoiceCode, InvoiceNo(invoices, line.SupplierInvoiceId));
            }
        }

        // The deleted lines give their amount back first; a deleted invoice may come back as a new line
        var balances = invoices.Values.ToDictionary(i => i.Id, i => (i.ClsAmt, i.BalAmt));
        foreach (var line in deleted)
        {
            var (clsAmt, balAmt) = balances[line.SupplierInvoiceId];
            balances[line.SupplierInvoiceId] = (clsAmt - line.ClsAmt, balAmt + line.ClsAmt);
        }

        var nextSeq = stored.Count == 0 ? 1 : stored.Max(l => l.Seq) + 1;
        var result = new List<ApClear>();
        foreach (var line in kept)
        {
            var invoice = invoices[line.SupplierInvoiceId];
            result.Add(new ApClear(
                line.Id, line.Seq, line.SupplierInvoiceId, line.ClsAmt, FxDiff(line.ClsAmt, header, invoice, baseCurrencyCode, rounder)));
        }
        foreach (var line in added)
        {
            var invoice = invoices.GetValueOrDefault(line.SupplierInvoiceId)
                ?? throw new DomainException(NotFoundCode, line.SupplierInvoiceId);
            var (clsAmt, balAmt) = balances[invoice.Id];
            CheckLine(header, invoice, balAmt, line.ClsAmt);
            balances[invoice.Id] = (clsAmt + line.ClsAmt, balAmt - line.ClsAmt);
            result.Add(new ApClear(null, nextSeq++, invoice.Id, line.ClsAmt, FxDiff(line.ClsAmt, header, invoice, baseCurrencyCode, rounder)));
        }

        var total = result.Sum(l => l.ClsAmt);
        EnsureTotals(header.PayAmt, total);
        var changed = deleted.Select(l => l.SupplierInvoiceId).Concat(added.Select(l => l.SupplierInvoiceId)).Distinct()
            .Select(id =>
            {
                var invoice = invoices[id];
                var (clsAmt, balAmt) = balances[id];
                return new InvoicePayment(id, clsAmt, balAmt, SupplierInvoiceRules.StatusOf(false, invoice.TotAmt, balAmt));
            })
            .ToList();
        return new ApPaymentCalculation(result, changed, total);
    }

    /// <summary>MM-BR-957, MM-BR-958: the total is not below 0 and the payment amount not below 0 or the total.</summary>
    /// <exception cref="DomainException">MM-E-957, MM-E-958.</exception>
    public static void EnsureTotals(decimal payAmt, decimal total)
    {
        if (total < 0)
        {
            throw new DomainException(TotalCode, total);
        }
        if (payAmt < 0 || payAmt < total)
        {
            throw new DomainException(PayAmtCode, payAmt, total);
        }
    }

    /// <summary>
    /// MM-BR-959: what deleting the payment gives back to each invoice. The invoice rows are locked by the caller.
    /// </summary>
    public static IReadOnlyList<InvoicePayment> Reverse(IReadOnlyList<StoredApClear> stored, IReadOnlyDictionary<long, PaymentInvoice> invoices) =>
        [.. stored.GroupBy(l => l.SupplierInvoiceId).Select(g =>
        {
            var invoice = invoices[g.Key];
            var amount = g.Sum(l => l.ClsAmt);
            var balAmt = invoice.BalAmt + amount;
            return new InvoicePayment(g.Key, invoice.ClsAmt - amount, balAmt, SupplierInvoiceRules.StatusOf(false, invoice.TotAmt, balAmt));
        })];

    /// <summary>MM-BR-965, BC-BR-414: amount × payment rate − amount × invoice rate, each in base currency.</summary>
    public static decimal FxDiff(decimal clsAmt, ApPaymentHeader header, PaymentInvoice invoice, string baseCurrencyCode, IAmountRounder rounder) =>
        ExchangeRate.FxDiff(clsAmt, header.ExchangeRate, invoice.ExchangeRate, baseCurrencyCode, rounder);

    // MM-BR-953, MM-BR-964, MM-BR-954, MM-BR-955 for a new line; balance is the invoice balance after the deleted lines
    private static void CheckLine(ApPaymentHeader header, PaymentInvoice invoice, decimal balance, decimal amount)
    {
        if (invoice.VendorId != header.VendorId || invoice.Status == SupplierInvoiceStatus.Void || balance == 0)
        {
            throw new DomainException(InvoiceCode, invoice.InvoiceNo);
        }
        if (invoice.CurrencyCode != header.CurrencyCode)
        {
            throw new DomainException(CurrencyMismatchCode, invoice.InvoiceNo, header.CurrencyCode);
        }
        if (amount == 0 || Math.Sign(amount) != Math.Sign(balance))
        {
            throw new DomainException(AmountCode, invoice.InvoiceNo, amount);
        }
        if (Math.Abs(amount) > Math.Abs(balance))
        {
            throw new DomainException(BalanceCode, invoice.InvoiceNo, balance);
        }
    }

    private static object InvoiceNo(IReadOnlyDictionary<long, PaymentInvoice> invoices, long id) =>
        invoices.GetValueOrDefault(id)?.InvoiceNo ?? (object)id;
}
