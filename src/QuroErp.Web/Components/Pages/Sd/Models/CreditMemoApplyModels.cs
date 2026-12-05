using System.Globalization;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Contracts.Sd.SalesInvoices;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// The invoice an application window shows (SD-UC-030). <see cref="CreditApplicationDto"/> is immutable, so the frame binds to this.
/// Id is the sales invoice; the amounts are the stored ones and ClsDt is the date new lines get (SD-BR-257).
/// </summary>
public sealed class CreditApplicationHeader
{
    public long Id { get; set; }
    public string? DnNo { get; set; }
    public string? Status { get; set; }
    public DateOnly? DnDt { get; set; }
    public long? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public string? CurrencyCode { get; set; }
    public decimal TotDnAmt { get; set; }
    public decimal PaidAmt { get; set; }
    public decimal AppliedAmt { get; set; }

    /// <summary>What this path's application took off the invoice (SD-BR-256).</summary>
    public decimal TotalAmt { get; set; }

    /// <summary>What the other path's application took off the invoice: AppliedAmt − TotalAmt (the receipt window's UsedAmt2).</summary>
    public decimal OtherPathAmt { get; set; }

    public decimal BalAmt { get; set; }

    /// <summary>The application date of the new lines, today by default (SD-BR-257).</summary>
    public DateOnly? ClsDt { get; set; }

    /// <summary>The invoice's, sent back on save (409 when another user changed it).</summary>
    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>No invoice yet (opened from the menu): new lines would be dated today.</summary>
    public static CreditApplicationHeader New() => new() { ClsDt = DateOnly.FromDateTime(DateTime.Today) };

    /// <summary>A row of the find dialog: an invoice found by number or customer.</summary>
    public static CreditApplicationHeader From(SalesInvoiceSummaryDto invoice) => new()
    {
        Id = invoice.Id,
        DnNo = invoice.DnNo,
        Status = invoice.Status,
        DnDt = invoice.DnDt,
        CustomerId = invoice.CustomerId,
        CustomerName = invoice.CustomerName,
        CurrencyCode = invoice.CurrencyCode,
        TotDnAmt = invoice.TotDnAmt,
        BalAmt = invoice.BalAmt,
    };

    public static CreditApplicationHeader From(CreditApplicationDto application) => new()
    {
        Id = application.SalesInvoiceId,
        DnNo = application.DnNo,
        Status = application.Status,
        CustomerId = application.CustomerId,
        CustomerName = application.CustomerName,
        CurrencyCode = application.CurrencyCode,
        TotDnAmt = application.TotDnAmt,
        PaidAmt = application.PaidAmt,
        AppliedAmt = application.AppliedAmt,
        TotalAmt = application.TotalAmt,
        OtherPathAmt = application.AppliedAmt - application.TotalAmt,
        BalAmt = application.BalAmt,
        ClsDt = DateOnly.FromDateTime(DateTime.Today),
        UpdatedAt = application.UpdatedAt,
    };

    /// <summary>
    /// The save request: saved lines kept go back unchanged with their Id, Credit Memos with an amount to use go as new lines, and
    /// saved lines left out are deleted (SD-BR-253, SD-BR-255).
    /// </summary>
    public SaveCreditApplicationRequest ToRequest(IEnumerable<CreditApplicationLine> lines) =>
        new(
            ClsDt ?? DateOnly.FromDateTime(DateTime.Today),
            [.. lines.Where(l => l.IsSaved() || (l.ClsAmt ?? 0m) != 0m).Select(l => l.ToRequest())],
            UpdatedAt);
}

/// <summary>
/// A line of the application grid (sd.credit-memo-apply.entry): a saved application line, or one of the customer's Credit Memos
/// with credit left that a new line can take an amount from (SD-BR-259).
/// </summary>
public sealed class CreditApplicationLine
{
    /// <summary>The saved line's id; null for a Credit Memo that is not on the application.</summary>
    public long? Id { get; set; }

    public long CreditMemoId { get; set; }

    /// <summary>The application date of a saved line (SD-BR-257); empty for a new one.</summary>
    public DateOnly? ApplyDt { get; set; }

    public DateOnly? CmDt { get; set; }
    public string? CmNo { get; set; }

    /// <summary>The credit the Credit Memo had left before this line (SD-BR-258).</summary>
    public decimal? CreditAmt { get; set; }

    /// <summary>The amount to use: stored on a saved line, entered on a Credit Memo (SD-BR-252).</summary>
    public decimal? ClsAmt { get; set; }

    /// <summary>The credit left after this line: CreditAmt − ClsAmt (SD-BR-258).</summary>
    public decimal? RemainingAmt { get; set; }

    /// <summary>A saved line cannot be changed, only deleted (SD-BR-255).</summary>
    public bool IsSaved() => Id is not null;

    public static CreditApplicationLine From(CreditApplicationLineDto line) => new()
    {
        Id = line.Id,
        CreditMemoId = line.CreditMemoId,
        ApplyDt = line.ClsDt,
        CmDt = line.CmDt,
        CmNo = line.CmNo,
        CreditAmt = line.CreditAmt,
        ClsAmt = line.ClsAmt,
        RemainingAmt = line.RemainingAmt,
    };

    /// <summary>A Credit Memo with credit left and nothing to use yet.</summary>
    public static CreditApplicationLine From(AvailableCreditMemoDto creditMemo) => new()
    {
        CreditMemoId = creditMemo.CreditMemoId,
        CmDt = creditMemo.DnDt,
        CmNo = creditMemo.DnNo,
        CreditAmt = creditMemo.CreditAmt,
        ClsAmt = 0m,
        RemainingAmt = creditMemo.CreditAmt,
    };

    /// <summary>The credit left after the amount to use (SD-BR-258), for display; the API stores its own.</summary>
    public decimal Remaining() => (CreditAmt ?? 0m) - (ClsAmt ?? 0m);

    public SaveCreditApplicationLineRequest ToRequest() => new(Id, CreditMemoId, ClsAmt ?? 0m);
}

/// <summary>
/// Display totals of the window (SD-BR-256, SD-BR-258): this path's applied total and the invoice balance after the lines on
/// screen. Saved lines marked for delete give their amount back; amounts to use on Credit Memos take it off.
/// </summary>
public sealed record CreditApplicationTotals(decimal TotalAmt, decimal BalAmt)
{
    /// <param name="header">The stored invoice amounts.</param>
    /// <param name="kept">The lines kept (lines marked for delete left out).</param>
    public static CreditApplicationTotals Of(CreditApplicationHeader header, IEnumerable<CreditApplicationLine> kept)
    {
        var list = kept.ToList();
        var savedKept = list.Where(l => l.IsSaved()).Sum(l => l.ClsAmt ?? 0m);
        var added = list.Where(l => !l.IsSaved()).Sum(l => l.ClsAmt ?? 0m);
        var deleted = header.TotalAmt - savedKept;
        return new CreditApplicationTotals(savedKept + added, header.BalAmt + deleted - added);
    }
}

/// <summary>When the invoice screen's Apply Credit button opens the window (TASK-SD-038).</summary>
public static class CreditApplicationAccess
{
    /// <summary>
    /// A saved invoice that is open, or partly paid or closed with a balance left; never a void one. A new invoice has nothing to
    /// apply to.
    /// </summary>
    public static bool CanOpen(SalesInvoiceHeader invoice) =>
        invoice.IsSaved && invoice.Status switch
        {
            SalesInvoiceStatus.Open => true,
            SalesInvoiceStatus.PartlyPaid or SalesInvoiceStatus.Closed => invoice.BalAmt > 0m,
            _ => false,
        };
}

/// <summary>Number formats of the application line columns: the invoice currency's amount decimals (BC-BR-421).</summary>
public static class CreditApplicationFormats
{
    public static IReadOnlyDictionary<string, string> Of(int amountDecimals)
    {
        var amount = "N" + amountDecimals.ToString(CultureInfo.InvariantCulture);
        return new Dictionary<string, string>
        {
            ["creditAmt"] = amount,
            ["clsAmt"] = amount,
            ["remainingAmt"] = amount,
        };
    }
}
