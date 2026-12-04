using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.SalesInvoices;

namespace QuroErp.Domain.Sd.ArReceipts;

/// <summary>
/// Header fields of a receipt (SD-BR-702, SD-BR-708, SD-BR-721): the customer, receipt date, payment method, document currency
/// and rate, reference number, received amount and remarks. Amounts are already rounded to the currency decimals (BC-BR-421).
/// </summary>
public sealed record ArReceiptHeader(
    long CustomerId, DateOnly ClsDt, string? PayMethod, string CurrencyCode, decimal ExchangeRate, string? RefNo, decimal ReceiveAmt,
    string? Remarks);

/// <summary>A sales invoice or Credit Memo as a receipt reads it while the invoice row is locked (SD-BR-703, SD-BR-705).</summary>
public sealed record ReceiptInvoice(
    long Id, string DnNo, string Type, string? Status, long CustomerId, string CurrencyCode, decimal ExchangeRate, decimal TotDnAmt,
    decimal BalAmt);

/// <summary>A saved receipt line (sd_ar_clear). Saved lines never change; to change one, delete it and add it again (SD-BR-706).</summary>
public sealed record StoredArClear(long Id, int Seq, long SalesInvoiceId, decimal ClsAmt, decimal DcAmt);

/// <summary>A line of a save request: a saved line with its Id, or a new line without one.</summary>
public sealed record ArClearInput(long? Id, long SalesInvoiceId, decimal ClsAmt, decimal DcAmt);

/// <summary>
/// A line with the values the server computed: seq (SD-BR-713) and the exchange difference in base currency (SD-BR-722). Id is
/// null for a new line.
/// </summary>
public sealed record ArClear(long? Id, int Seq, long SalesInvoiceId, decimal ClsAmt, decimal DcAmt, decimal FxDiffBaseAmt);

/// <summary>The new balance and status of an invoice a save changes (SD-BR-705, SD-BR-712).</summary>
public sealed record InvoiceReceipt(long SalesInvoiceId, decimal BalAmt, string Status);

/// <summary>
/// What a checked save writes: the lines to keep and add, the invoices to change, the receipt total and the discount total
/// (SD-BR-707).
/// </summary>
public sealed record ArReceiptCalculation(IReadOnlyList<ArClear> Lines, IReadOnlyList<InvoiceReceipt> Invoices, decimal TotalAmt, decimal DcAmt);

/// <summary>
/// AR receipt rules checked on the server before save (SD-UC-029, docs/business-rules/SD/ar-receipt.md). A receipt clears sales
/// invoices of one customer in one currency; the invoice rows are locked by the caller.
/// </summary>
public static class ArReceiptRules
{
    /// <summary>The code Major of the payment method (SD-BR-702).</summary>
    public const string PaymentMethodMajor = "AR_PAYMENT_METHOD";

    /// <summary>The customer, receipt date or payment method is missing, or the method is not in use (SD-BR-702). Arg: field.</summary>
    public const string RequiredCode = "SD-E-702";

    /// <summary>
    /// The line's invoice is of another customer, void, a Credit Memo, has no balance, or is on the receipt twice (SD-BR-703).
    /// Arg: invoice number.
    /// </summary>
    public const string InvoiceCode = "SD-E-703";

    /// <summary>A line amount or discount below 0, or both 0 (SD-BR-704). Args: invoice number, amount, discount.</summary>
    public const string AmountCode = "SD-E-704";

    /// <summary>The line would turn the invoice balance below 0 (SD-BR-705). Args: invoice number, balance.</summary>
    public const string BalanceCode = "SD-E-705";

    /// <summary>A saved line was changed (SD-BR-706). Arg: invoice number, or the line id when its invoice is unknown.</summary>
    public const string SavedLineCode = "SD-E-706";

    /// <summary>The received amount is below 0 or below the receipt total (SD-BR-708). Args: received amount, total.</summary>
    public const string ReceiveAmtCode = "SD-E-708";

    /// <summary>The customer of a saved receipt changed (SD-BR-714). Arg: receipt number.</summary>
    public const string CustomerLockedCode = "SD-E-714";

    /// <summary>
    /// The line's invoice is in another currency, or the currency changed while lines are saved (SD-BR-721). Args: invoice number
    /// (empty for the header), receipt currency.
    /// </summary>
    public const string CurrencyMismatchCode = "SD-E-721";

    /// <summary>The customer or an invoice does not exist in the company. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    /// <summary>SD-BR-701: CR + yymm of the receipt date + 6 digits.</summary>
    public static DocumentNumberFormat NumberFormat => DocumentNumberFormat.ArReceipt;

    /// <summary>SD-BR-702, SD-BR-721, BC-BR-412: required header fields and the rate (above 0, 1 for the base currency).</summary>
    /// <param name="payMethodInUse">The payment method is an in-use AR_PAYMENT_METHOD code.</param>
    /// <exception cref="DomainException">SD-E-702; SD-E-907 for a bad rate; BC-E-423 for more than 10 rate decimals.</exception>
    public static void CheckHeader(ArReceiptHeader header, bool payMethodInUse, string baseCurrencyCode)
    {
        if (header.CustomerId <= 0)
        {
            throw new DomainException(RequiredCode, "customerId");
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

    /// <summary>SD-BR-714, SD-BR-721: a saved receipt keeps its customer, and its currency while it has lines.</summary>
    /// <exception cref="DomainException">SD-E-714, SD-E-721.</exception>
    public static void EnsureHeaderChange(
        string receiptNo, long storedCustomerId, string storedCurrencyCode, bool hasSavedLines, ArReceiptHeader header)
    {
        if (header.CustomerId != storedCustomerId)
        {
            throw new DomainException(CustomerLockedCode, receiptNo);
        }
        if (hasSavedLines && header.CurrencyCode != storedCurrencyCode)
        {
            throw new DomainException(CurrencyMismatchCode, "", storedCurrencyCode);
        }
    }

    /// <summary>
    /// Checks the lines and computes what the save writes. Saved lines come back unchanged (SD-BR-706) and the ones left out are
    /// deleted, giving their amount and discount back to the invoice (SD-BR-705). A new line must name an invoice (not a Credit
    /// Memo) of the customer in the receipt currency that is not void and has a balance, once per receipt (SD-BR-703,
    /// SD-BR-721), with an amount and discount of 0 or more and above 0 together (SD-BR-704) that do not turn the balance below 0
    /// (SD-BR-705). The totals are the sums of the lines (SD-BR-707) and the received amount is not below the receipt total
    /// (SD-BR-708). Every line gets its exchange difference at the receipt rate (SD-BR-722).
    /// </summary>
    /// <param name="stored">The receipt's saved lines (empty for a new receipt).</param>
    /// <param name="invoices">Every invoice of the saved and new lines, locked.</param>
    /// <exception cref="DomainException">SD-E-703, 704, 705, 706, 708, 721, Common-E-006; BC-E-412.</exception>
    public static ArReceiptCalculation Calculate(
        ArReceiptHeader header, IReadOnlyList<StoredArClear> stored, IReadOnlyList<ArClearInput> lines,
        IReadOnlyDictionary<long, ReceiptInvoice> invoices, string baseCurrencyCode, IAmountRounder rounder)
    {
        var storedById = stored.ToDictionary(l => l.Id);
        var kept = new List<StoredArClear>();
        foreach (var line in lines.Where(l => l.Id is not null))
        {
            var saved = storedById.GetValueOrDefault(line.Id!.Value)
                ?? throw new DomainException(SavedLineCode, line.Id.Value);
            if (line.SalesInvoiceId != saved.SalesInvoiceId || line.ClsAmt != saved.ClsAmt || line.DcAmt != saved.DcAmt)
            {
                throw new DomainException(SavedLineCode, InvoiceNo(invoices, saved.SalesInvoiceId));
            }
            kept.Add(saved);
        }
        var keptIds = kept.Select(l => l.Id).ToHashSet();
        var deleted = stored.Where(l => !keptIds.Contains(l.Id)).ToList();
        var added = lines.Where(l => l.Id is null).ToList();

        // SD-BR-703: an invoice once per receipt
        var onReceipt = new HashSet<long>(kept.Select(l => l.SalesInvoiceId));
        foreach (var line in added)
        {
            if (!onReceipt.Add(line.SalesInvoiceId))
            {
                throw new DomainException(InvoiceCode, InvoiceNo(invoices, line.SalesInvoiceId));
            }
        }

        // The deleted lines give their amount and discount back first; a deleted invoice may come back as a new line
        var balances = invoices.Values.ToDictionary(i => i.Id, i => i.BalAmt);
        foreach (var line in deleted)
        {
            balances[line.SalesInvoiceId] += line.ClsAmt + line.DcAmt;
        }

        var nextSeq = stored.Count == 0 ? 1 : stored.Max(l => l.Seq) + 1;
        var result = new List<ArClear>();
        foreach (var line in kept)
        {
            var invoice = invoices[line.SalesInvoiceId];
            result.Add(new ArClear(
                line.Id, line.Seq, line.SalesInvoiceId, line.ClsAmt, line.DcAmt, FxDiff(line.ClsAmt, header, invoice, baseCurrencyCode, rounder)));
        }
        foreach (var line in added)
        {
            var invoice = invoices.GetValueOrDefault(line.SalesInvoiceId)
                ?? throw new DomainException(NotFoundCode, line.SalesInvoiceId);
            var balance = balances[invoice.Id];
            CheckLine(header, invoice, balance, line.ClsAmt, line.DcAmt);
            balances[invoice.Id] = balance - line.ClsAmt - line.DcAmt;
            result.Add(new ArClear(
                null, nextSeq++, invoice.Id, line.ClsAmt, line.DcAmt, FxDiff(line.ClsAmt, header, invoice, baseCurrencyCode, rounder)));
        }

        var total = result.Sum(l => l.ClsAmt);
        EnsureReceiveAmt(header.ReceiveAmt, total);
        var changed = deleted.Select(l => l.SalesInvoiceId).Concat(added.Select(l => l.SalesInvoiceId)).Distinct()
            .Select(id => new InvoiceReceipt(id, balances[id], SalesInvoiceStatus.Of(false, invoices[id].TotDnAmt, balances[id])))
            .ToList();
        return new ArReceiptCalculation(result, changed, total, result.Sum(l => l.DcAmt));
    }

    /// <summary>SD-BR-708: the received amount is not below 0 or the receipt total (the line amounts, discounts left out).</summary>
    /// <exception cref="DomainException">SD-E-708.</exception>
    public static void EnsureReceiveAmt(decimal receiveAmt, decimal total)
    {
        if (receiveAmt < 0 || receiveAmt < total)
        {
            throw new DomainException(ReceiveAmtCode, receiveAmt, total);
        }
    }

    /// <summary>SD-BR-709: what deleting the receipt gives back to each invoice. The invoice rows are locked by the caller.</summary>
    public static IReadOnlyList<InvoiceReceipt> Reverse(IReadOnlyList<StoredArClear> stored, IReadOnlyDictionary<long, ReceiptInvoice> invoices) =>
        [.. stored.GroupBy(l => l.SalesInvoiceId).Select(g =>
        {
            var invoice = invoices[g.Key];
            var balAmt = invoice.BalAmt + g.Sum(l => l.ClsAmt + l.DcAmt);
            return new InvoiceReceipt(g.Key, balAmt, SalesInvoiceStatus.Of(false, invoice.TotDnAmt, balAmt));
        })];

    /// <summary>SD-BR-722, BC-BR-414: amount × receipt rate − amount × invoice rate, each in base currency.</summary>
    public static decimal FxDiff(decimal clsAmt, ArReceiptHeader header, ReceiptInvoice invoice, string baseCurrencyCode, IAmountRounder rounder) =>
        ExchangeRate.FxDiff(clsAmt, header.ExchangeRate, invoice.ExchangeRate, baseCurrencyCode, rounder);

    // SD-BR-703, SD-BR-721, SD-BR-704, SD-BR-705 for a new line; balance is the invoice balance after the deleted lines
    private static void CheckLine(ArReceiptHeader header, ReceiptInvoice invoice, decimal balance, decimal amount, decimal discount)
    {
        if (invoice.CustomerId != header.CustomerId || invoice.Type != SalesInvoiceTypes.Invoice
            || invoice.Status == SalesInvoiceStatus.Void || balance <= 0)
        {
            throw new DomainException(InvoiceCode, invoice.DnNo);
        }
        if (invoice.CurrencyCode != header.CurrencyCode)
        {
            throw new DomainException(CurrencyMismatchCode, invoice.DnNo, header.CurrencyCode);
        }
        if (amount < 0 || discount < 0 || amount + discount <= 0)
        {
            throw new DomainException(AmountCode, invoice.DnNo, amount, discount);
        }
        if (amount + discount > balance)
        {
            throw new DomainException(BalanceCode, invoice.DnNo, balance);
        }
    }

    private static object InvoiceNo(IReadOnlyDictionary<long, ReceiptInvoice> invoices, long id) =>
        invoices.GetValueOrDefault(id)?.DnNo ?? (object)id;
}
