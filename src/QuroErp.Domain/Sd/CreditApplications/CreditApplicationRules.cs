using System.Globalization;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.SalesInvoices;

namespace QuroErp.Domain.Sd.CreditApplications;

/// <summary>
/// A sales invoice or Credit Memo as an application reads it while its row is locked. Amounts are as stored: an invoice's are
/// positive, a Credit Memo's negative (SD-BR-201).
/// </summary>
public sealed record ApplyDocument(
    long Id, string DnNo, string Type, string? Status, long CustomerId, string CurrencyCode, decimal ExchangeRate, decimal TotDnAmt,
    decimal BalAmt);

/// <summary>A saved application line (sd_cm_clear). Its amount never changes; to change it, delete the line and add it again (SD-BR-255).</summary>
public sealed record StoredCmClear(long Id, long CreditMemoId, DateOnly ClsDt, decimal ClsAmt, decimal CreditAmt);

/// <summary>A line of a save request: a saved line with its Id, or a new line without one. ClsAmt is positive.</summary>
public sealed record CmClearInput(long? Id, long CreditMemoId, decimal ClsAmt);

/// <summary>
/// A new line with the values the server computed: the application date (SD-BR-257), the Credit Memo's remaining credit before
/// it (SD-BR-258) and the exchange difference in base currency (SD-BR-262, BC-BR-414).
/// </summary>
public sealed record CmClear(long CreditMemoId, DateOnly ClsDt, decimal ClsAmt, decimal CreditAmt, decimal FxDiffBaseAmt);

/// <summary>The new balance and status of an invoice or Credit Memo a save changes (SD-BR-253).</summary>
public sealed record DocumentBalance(long SalesInvoiceId, decimal BalAmt, string Status);

/// <summary>
/// What a checked save writes. Added are the new lines and DeletedLineIds the saved lines to delete. TotalAmt is the sum of the
/// lines that stay (SD-BR-256) and ClsDt the date of the last of them (SD-BR-257); ClsDt is null when none stays and the header goes.
/// </summary>
public sealed record CreditApplicationCalculation(
    IReadOnlyList<CmClear> Added, IReadOnlyList<long> DeletedLineIds, IReadOnlyList<DocumentBalance> Documents, decimal TotalAmt,
    DateOnly? ClsDt);

/// <summary>
/// Credit Memo application rules checked on the server before save (SD-UC-030, docs/business-rules/SD/credit-apply.md). An
/// application takes a Credit Memo's remaining credit off an invoice of the same customer: the invoice balance goes down and the
/// Credit Memo balance (negative) goes up toward 0. The caller locks the invoice and the Credit Memos.
/// </summary>
public static class CreditApplicationRules
{
    /// <summary>Applied from the invoice screen (SD-UC-030).</summary>
    public const string FromInvoice = "I";

    /// <summary>Applied from the receipt screen (SD-UC-031).</summary>
    public const string FromReceipt = "C";

    /// <summary>
    /// The Credit Memo or the invoice can't take the application: another customer, void, no balance, or not of its type (SD-BR-251).
    /// Args: Credit Memo number, invoice number.
    /// </summary>
    public const string DocumentCode = "SD-E-251";

    /// <summary>
    /// The amount is not above 0, or above the remaining credit or the invoice balance (SD-BR-252). Args: Credit Memo number, amount,
    /// remaining credit, invoice balance.
    /// </summary>
    public const string AmountCode = "SD-E-252";

    /// <summary>The Credit Memo is on the application twice (SD-BR-254). Arg: Credit Memo number.</summary>
    public const string DuplicateCode = "SD-E-254";

    /// <summary>A saved line was changed or is not on this application (SD-BR-255). Arg: Credit Memo number, or the line id.</summary>
    public const string SavedLineCode = "SD-E-255";

    /// <summary>The Credit Memo is in another currency than the invoice (SD-BR-262). Args: Credit Memo number, its currency, invoice currency.</summary>
    public const string CurrencyCode = "SD-E-262";

    /// <summary>Common-E-005 with the field name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>A Credit Memo does not exist in the company. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    /// <summary>The application path is I (invoice screen) or C (receipt screen), I when none is given; the rules are the same.</summary>
    /// <exception cref="DomainException">Common-E-005 for any other value.</exception>
    public static string Flag(string? applyFlag)
    {
        var flag = string.IsNullOrWhiteSpace(applyFlag) ? FromInvoice : applyFlag.Trim().ToUpperInvariant();
        return flag is FromInvoice or FromReceipt ? flag : throw new DomainException(RequiredCode, "applyFlag");
    }

    /// <summary>The most invoices one history read takes: a receipt's lines (SD-BR-260).</summary>
    public const int MaxHistoryInvoices = 200;

    /// <summary>
    /// SD-BR-260: the invoices of a history read, given as ids separated by commas (the receipt lines' invoices). Repeated ids count once.
    /// </summary>
    /// <exception cref="DomainException">Common-E-005 for no id, an id that is not a number above 0, or more than 200 ids.</exception>
    public static IReadOnlyList<long> HistoryIds(string? salesInvoiceIds)
    {
        const string field = "salesInvoiceIds";
        var parts = (salesInvoiceIds ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var ids = new List<long>();
        foreach (var part in parts)
        {
            if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            {
                throw new DomainException(RequiredCode, field);
            }
            if (!ids.Contains(id))
            {
                ids.Add(id);
            }
        }
        return ids.Count is > 0 and <= MaxHistoryInvoices ? ids : throw new DomainException(RequiredCode, field);
    }

    /// <summary>
    /// Checks the lines and computes what the save writes. Saved lines come back unchanged (SD-BR-255) and the ones left out are
    /// deleted, giving the amount back to the invoice and the Credit Memo (SD-BR-253). A new line names a Credit Memo of the invoice's
    /// customer, once per application (SD-BR-254), in the invoice currency (SD-BR-262), that is not void and has credit left; the
    /// invoice is not void and has a balance (SD-BR-251). The amount is above 0 and not above the remaining credit or the invoice
    /// balance (SD-BR-252). New lines are dated clsDt (SD-BR-257) and keep the credit left before them (SD-BR-258).
    /// </summary>
    /// <param name="invoice">The invoice, locked.</param>
    /// <param name="stored">The application's saved lines in id order (empty when there is none).</param>
    /// <param name="creditMemos">Every Credit Memo of the saved and new lines that exists in the company, locked.</param>
    /// <exception cref="DomainException">SD-E-251, 252, 254, 255, 262; Common-E-005 for clsDt; Common-E-006; BC-E-412.</exception>
    public static CreditApplicationCalculation Calculate(
        ApplyDocument invoice, DateOnly clsDt, IReadOnlyList<StoredCmClear> stored, IReadOnlyList<CmClearInput> lines,
        IReadOnlyDictionary<long, ApplyDocument> creditMemos, string baseCurrencyCode, IAmountRounder rounder)
    {
        var storedById = stored.ToDictionary(l => l.Id);
        var kept = new List<StoredCmClear>();
        var keptIds = new HashSet<long>();
        foreach (var line in lines.Where(l => l.Id is not null))
        {
            var saved = storedById.GetValueOrDefault(line.Id!.Value) ?? throw new DomainException(SavedLineCode, line.Id.Value);
            if (!keptIds.Add(saved.Id))
            {
                throw new DomainException(DuplicateCode, CreditMemoNo(creditMemos, saved.CreditMemoId));
            }
            if (line.CreditMemoId != saved.CreditMemoId || line.ClsAmt != saved.ClsAmt)
            {
                throw new DomainException(SavedLineCode, CreditMemoNo(creditMemos, saved.CreditMemoId));
            }
            kept.Add(saved);
        }
        var deleted = stored.Where(l => !keptIds.Contains(l.Id)).ToList();
        var added = lines.Where(l => l.Id is null).ToList();
        if (added.Count > 0 && clsDt == default)
        {
            throw new DomainException(RequiredCode, "clsDt");
        }

        // SD-BR-254: a Credit Memo once per application
        var onApplication = kept.Select(l => l.CreditMemoId).ToHashSet();
        foreach (var line in added)
        {
            if (!onApplication.Add(line.CreditMemoId))
            {
                throw new DomainException(DuplicateCode, CreditMemoNo(creditMemos, line.CreditMemoId));
            }
        }

        // SD-BR-253: the deleted lines give their amount back first; a deleted Credit Memo may come back as a new line
        var invoiceBalance = invoice.BalAmt;
        var balances = creditMemos.Values.ToDictionary(c => c.Id, c => c.BalAmt);
        foreach (var line in deleted)
        {
            invoiceBalance += line.ClsAmt;
            balances[line.CreditMemoId] -= line.ClsAmt;
        }

        var result = new List<CmClear>();
        foreach (var line in added)
        {
            var creditMemo = creditMemos.GetValueOrDefault(line.CreditMemoId) ?? throw new DomainException(NotFoundCode, line.CreditMemoId);
            var credit = -balances[creditMemo.Id];
            // BC-BR-421: the amount in the invoice currency's decimals
            var amount = rounder.Round(line.ClsAmt, invoice.CurrencyCode);
            CheckLine(invoice, invoiceBalance, creditMemo, credit, amount);
            invoiceBalance -= amount;
            balances[creditMemo.Id] += amount;
            result.Add(new CmClear(
                creditMemo.Id, clsDt, amount, credit,
                ExchangeRate.FxDiff(amount, creditMemo.ExchangeRate, invoice.ExchangeRate, baseCurrencyCode, rounder)));
        }

        var changed = deleted.Select(l => l.CreditMemoId).Concat(result.Select(l => l.CreditMemoId)).Distinct().ToList();
        var documents = changed
            .Select(id => new DocumentBalance(id, balances[id], SalesInvoiceStatus.Of(false, creditMemos[id].TotDnAmt, balances[id])))
            .ToList();
        if (changed.Count > 0)
        {
            documents.Insert(0, new DocumentBalance(invoice.Id, invoiceBalance, SalesInvoiceStatus.Of(false, invoice.TotDnAmt, invoiceBalance)));
        }
        var total = kept.Sum(l => l.ClsAmt) + result.Sum(l => l.ClsAmt);
        // SD-BR-257: the header shows the date of the last application that stays; new lines are the last
        DateOnly? headerDt = result.Count > 0 ? clsDt : kept.Count > 0 ? kept[^1].ClsDt : null;
        return new CreditApplicationCalculation(result, [.. deleted.Select(l => l.Id)], documents, total, headerDt);
    }

    // SD-BR-251, SD-BR-262, SD-BR-252 for a new line; the balances are after the deleted lines and the lines before it
    private static void CheckLine(ApplyDocument invoice, decimal invoiceBalance, ApplyDocument creditMemo, decimal credit, decimal amount)
    {
        if (creditMemo.Type != SalesInvoiceTypes.CreditMemo || creditMemo.Status == SalesInvoiceStatus.Void || credit <= 0
            || creditMemo.CustomerId != invoice.CustomerId
            || invoice.Type != SalesInvoiceTypes.Invoice || invoice.Status == SalesInvoiceStatus.Void || invoiceBalance <= 0)
        {
            throw new DomainException(DocumentCode, creditMemo.DnNo, invoice.DnNo);
        }
        if (creditMemo.CurrencyCode != invoice.CurrencyCode)
        {
            throw new DomainException(CurrencyCode, creditMemo.DnNo, creditMemo.CurrencyCode, invoice.CurrencyCode);
        }
        if (amount <= 0 || amount > credit || amount > invoiceBalance)
        {
            throw new DomainException(AmountCode, creditMemo.DnNo, amount, credit, invoiceBalance);
        }
    }

    private static object CreditMemoNo(IReadOnlyDictionary<long, ApplyDocument> creditMemos, long id) =>
        creditMemos.GetValueOrDefault(id)?.DnNo ?? (object)id;
}
