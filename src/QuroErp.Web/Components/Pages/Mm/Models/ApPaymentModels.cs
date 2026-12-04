using QuroErp.Contracts.Mm.ApPayments;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// AP payment header on the payment screen (MM-UC-020). <see cref="ApPaymentDto"/> is immutable, so the frame binds to this. The
/// total of the lines and the unapplied amount are the server's once saved (MM-BR-957, MM-BR-958); the screen shows display values.
/// </summary>
public sealed class ApPaymentHeader
{
    public long Id { get; set; }

    /// <summary>CP + yymm + 6 digits (MM-BR-951).</summary>
    public string? ClsApNo { get; set; }

    public long? VendorId { get; set; }
    public string? VendorName { get; set; }
    public DateOnly? ClsDt { get; set; }

    /// <summary>An AP_PAYMENT_METHOD code (MM-BR-952).</summary>
    public string? PayMethod { get; set; }

    public string? CurrencyCode { get; set; }
    public decimal? ExchangeRate { get; set; }
    public string? RefNo { get; set; }
    public decimal? PayAmt { get; set; }
    public decimal TotalAmt { get; set; }
    public string? Remarks { get; set; }

    /// <summary>The stored payment has lines, so its currency cannot change (MM-BR-964).</summary>
    public bool HasSavedLines { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    public QuroAudit ToAudit() => new(CreatedBy, CreatedAt, UpdatedBy, UpdatedAt);

    /// <summary>A row of the find dialog: number, date, vendor, method, payment amount and total.</summary>
    public static ApPaymentHeader From(ApPaymentSummaryDto payment) => new()
    {
        Id = payment.Id,
        ClsApNo = payment.ClsApNo,
        ClsDt = payment.ClsDt,
        VendorId = payment.VendorId,
        VendorName = payment.VendorName,
        PayMethod = payment.PayMethod,
        CurrencyCode = payment.CurrencyCode,
        PayAmt = payment.PayAmt,
        TotalAmt = payment.TotalAmt,
    };

    public static ApPaymentHeader From(ApPaymentDto payment) => new()
    {
        Id = payment.Id,
        ClsApNo = payment.ClsApNo,
        VendorId = payment.VendorId,
        VendorName = payment.VendorName,
        ClsDt = payment.ClsDt,
        PayMethod = payment.PayMethod,
        CurrencyCode = payment.CurrencyCode,
        ExchangeRate = payment.ExchangeRate,
        RefNo = payment.RefNo,
        PayAmt = payment.PayAmt,
        TotalAmt = payment.TotalAmt,
        Remarks = payment.Remarks,
        HasSavedLines = payment.Lines.Count > 0,
        UpdatedAt = payment.UpdatedAt,
        CreatedAt = payment.CreatedAt,
        CreatedBy = payment.CreatedBy,
        UpdatedBy = payment.UpdatedBy,
    };

    /// <summary>The save request with the kept lines in screen order (saved lines left out are deleted, MM-BR-956).</summary>
    public SaveApPaymentRequest ToRequest(bool isNew, IEnumerable<ApPaymentLine> lines) =>
        new(
            VendorId ?? 0,
            ClsDt ?? DateOnly.FromDateTime(DateTime.Today),
            Clean(PayMethod),
            Clean(CurrencyCode),
            ExchangeRate,
            Clean(RefNo),
            PayAmt ?? 0m,
            Clean(Remarks),
            [.. lines.Select(l => l.ToRequest())],
            isNew ? null : UpdatedAt);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>A line of the payment grid (mm.ap-payment.entry) and the supplier invoice it pays.</summary>
public sealed class ApPaymentLine
{
    public long Id { get; set; }
    public int? Seq { get; set; }
    public long? SupplierInvoiceId { get; set; }
    public string? InvoiceNo { get; set; }

    /// <summary>INV, or DM for a Debit Memo.</summary>
    public string? Type { get; set; }

    public DateOnly? InvoiceDt { get; set; }
    public DateOnly? DueDt { get; set; }

    /// <summary>The vendor's invoice number.</summary>
    public string? InvoiceRefNo { get; set; }

    public decimal? TotAmt { get; set; }
    public decimal? BalAmt { get; set; }

    /// <summary>The amount paid on the invoice, negative for a Debit Memo (MM-BR-954).</summary>
    public decimal? ClsAmt { get; set; }

    /// <summary>A saved line cannot be changed, only deleted and entered again (MM-BR-956).</summary>
    public bool IsSaved() => Id != 0;

    public static ApPaymentLine From(ApPaymentLineDto line) => new()
    {
        Id = line.Id,
        Seq = line.Seq,
        SupplierInvoiceId = line.SupplierInvoiceId,
        InvoiceNo = line.InvoiceNo,
        Type = line.Type,
        InvoiceDt = line.InvoiceDt,
        DueDt = line.DueDt,
        InvoiceRefNo = line.RefNo,
        TotAmt = line.TotAmt,
        BalAmt = line.BalAmt,
        ClsAmt = line.ClsAmt,
    };

    /// <summary>
    /// A line imported from an open invoice: the amount is the balance, which is negative for a Debit Memo (MM-BR-954,
    /// MM-BR-961).
    /// </summary>
    public static ApPaymentLine From(OpenSupplierInvoiceDto invoice) => new()
    {
        SupplierInvoiceId = invoice.SupplierInvoiceId,
        InvoiceNo = invoice.InvoiceNo,
        Type = invoice.Type,
        InvoiceDt = invoice.InvoiceDt,
        DueDt = invoice.DueDt,
        InvoiceRefNo = invoice.RefNo,
        TotAmt = invoice.TotAmt,
        BalAmt = invoice.BalAmt,
        ClsAmt = invoice.BalAmt,
    };

    /// <summary>A saved line goes back as it was stored, with its Id; a new line sends what the user entered.</summary>
    public SaveApPaymentLineRequest ToRequest() => new(IsSaved() ? Id : null, SupplierInvoiceId ?? 0, ClsAmt ?? 0m);
}

/// <summary>Display totals of the payment (MM-BR-957, MM-BR-958): the line sum and what is left of the payment amount.</summary>
public sealed record ApPaymentTotals(decimal Total, decimal Unapplied)
{
    public static ApPaymentTotals Of(decimal? payAmt, IEnumerable<ApPaymentLine> lines)
    {
        var total = lines.Sum(l => l.ClsAmt ?? 0m);
        return new ApPaymentTotals(total, (payAmt ?? 0m) - total);
    }
}

/// <summary>Number formats of the payment line columns: the document currency's amount decimals (BC-BR-421).</summary>
public static class ApPaymentFormats
{
    public static IReadOnlyDictionary<string, string> Of(int amountDecimals)
    {
        var amount = "N" + amountDecimals.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new Dictionary<string, string> { ["totAmt"] = amount, ["balAmt"] = amount, ["clsAmt"] = amount };
    }
}
