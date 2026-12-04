using QuroErp.Contracts.Sd.ArReceipts;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// AR receipt header on the receipt screen (SD-UC-029). <see cref="ArReceiptDto"/> is immutable, so the frame binds to this. The
/// totals and the unapplied amount are the server's once saved (SD-BR-707, SD-BR-708); the screen shows display values.
/// </summary>
public sealed class ArReceiptHeader
{
    public long Id { get; set; }

    /// <summary>CR + yymm + 6 digits (SD-BR-701).</summary>
    public string? ClsArNo { get; set; }

    public long? CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public DateOnly? ClsDt { get; set; }

    /// <summary>An AR_PAYMENT_METHOD code (SD-BR-702).</summary>
    public string? PayMethod { get; set; }

    public string? CurrencyCode { get; set; }
    public decimal? ExchangeRate { get; set; }
    public string? RefNo { get; set; }
    public decimal? ReceiveAmt { get; set; }
    public decimal TotalAmt { get; set; }
    public string? Remarks { get; set; }

    /// <summary>The stored receipt has lines, so its currency cannot change (SD-BR-721).</summary>
    public bool HasSavedLines { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }

    public QuroAudit ToAudit() => new(CreatedBy, CreatedAt, UpdatedBy, UpdatedAt);

    /// <summary>A row of the find dialog: number, date, customer, method, received amount and total.</summary>
    public static ArReceiptHeader From(ArReceiptSummaryDto receipt) => new()
    {
        Id = receipt.Id,
        ClsArNo = receipt.ClsArNo,
        ClsDt = receipt.ClsDt,
        CustomerId = receipt.CustomerId,
        CustomerName = receipt.CustomerName,
        PayMethod = receipt.PayMethod,
        CurrencyCode = receipt.CurrencyCode,
        ReceiveAmt = receipt.ReceiveAmt,
        TotalAmt = receipt.TotalAmt,
    };

    public static ArReceiptHeader From(ArReceiptDto receipt) => new()
    {
        Id = receipt.Id,
        ClsArNo = receipt.ClsArNo,
        CustomerId = receipt.CustomerId,
        CustomerName = receipt.CustomerName,
        ClsDt = receipt.ClsDt,
        PayMethod = receipt.PayMethod,
        CurrencyCode = receipt.CurrencyCode,
        ExchangeRate = receipt.ExchangeRate,
        RefNo = receipt.RefNo,
        ReceiveAmt = receipt.ReceiveAmt,
        TotalAmt = receipt.TotalAmt,
        Remarks = receipt.Remarks,
        HasSavedLines = receipt.Lines.Count > 0,
        UpdatedAt = receipt.UpdatedAt,
        CreatedAt = receipt.CreatedAt,
        CreatedBy = receipt.CreatedBy,
        UpdatedBy = receipt.UpdatedBy,
    };

    /// <summary>The save request with the kept lines in screen order (saved lines left out are deleted, SD-BR-709).</summary>
    public SaveArReceiptRequest ToRequest(bool isNew, IEnumerable<ArReceiptLine> lines) =>
        new(
            CustomerId ?? 0,
            ClsDt ?? DateOnly.FromDateTime(DateTime.Today),
            Clean(PayMethod),
            Clean(CurrencyCode),
            ExchangeRate,
            Clean(RefNo),
            ReceiveAmt ?? 0m,
            Clean(Remarks),
            [.. lines.Select(l => l.ToRequest())],
            isNew ? null : UpdatedAt);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>A line of the receipt grid (sd.ar-receipt.entry) and the sales invoice it clears.</summary>
public sealed class ArReceiptLine
{
    public long Id { get; set; }
    public int? Seq { get; set; }
    public long? SalesInvoiceId { get; set; }
    public string? DnNo { get; set; }
    public DateOnly? DnDt { get; set; }
    public DateOnly? DueDt { get; set; }
    public decimal? TotDnAmt { get; set; }
    public decimal? BalAmt { get; set; }

    /// <summary>The amount received on the invoice (SD-BR-704).</summary>
    public decimal? ClsAmt { get; set; }

    /// <summary>The Credit Memos applied to the invoice, read only (SD-BR-260).</summary>
    public decimal? CreditAmt { get; set; }

    /// <summary>The discount given on the invoice (SD-BR-704).</summary>
    public decimal? DcAmt { get; set; }

    /// <summary>A saved line cannot be changed, only deleted and entered again (SD-BR-706).</summary>
    public bool IsSaved() => Id != 0;

    public static ArReceiptLine From(ArReceiptLineDto line) => new()
    {
        Id = line.Id,
        Seq = line.Seq,
        SalesInvoiceId = line.SalesInvoiceId,
        DnNo = line.DnNo,
        DnDt = line.DnDt,
        DueDt = line.DueDt,
        TotDnAmt = line.TotDnAmt,
        BalAmt = line.BalAmt,
        ClsAmt = line.ClsAmt,
        CreditAmt = line.CreditAmt,
        DcAmt = line.DcAmt,
    };

    /// <summary>A line imported from an open invoice: the amount is the balance and the discount 0 (SD-BR-711).</summary>
    public static ArReceiptLine From(OpenSalesInvoiceDto invoice) => new()
    {
        SalesInvoiceId = invoice.SalesInvoiceId,
        DnNo = invoice.DnNo,
        DnDt = invoice.DnDt,
        DueDt = invoice.DueDt,
        TotDnAmt = invoice.TotDnAmt,
        BalAmt = invoice.BalAmt,
        ClsAmt = invoice.BalAmt,
        CreditAmt = invoice.CreditAmt,
        DcAmt = 0m,
    };

    /// <summary>A saved line goes back as it was stored, with its Id; a new line sends what the user entered.</summary>
    public SaveArReceiptLineRequest ToRequest() => new(IsSaved() ? Id : null, SalesInvoiceId ?? 0, ClsAmt ?? 0m, DcAmt ?? 0m);
}

/// <summary>
/// Display totals of the receipt (SD-BR-707, SD-BR-708): the sum of the line amounts, the sum of the discounts and what is left
/// of the received amount.
/// </summary>
public sealed record ArReceiptTotals(decimal Total, decimal Discount, decimal Unapplied)
{
    public static ArReceiptTotals Of(decimal? receiveAmt, IEnumerable<ArReceiptLine> lines)
    {
        var list = lines.ToList();
        var total = list.Sum(l => l.ClsAmt ?? 0m);
        return new ArReceiptTotals(total, list.Sum(l => l.DcAmt ?? 0m), (receiveAmt ?? 0m) - total);
    }
}

/// <summary>Number formats of the receipt line columns: the document currency's amount decimals (BC-BR-421).</summary>
public static class ArReceiptFormats
{
    public static IReadOnlyDictionary<string, string> Of(int amountDecimals)
    {
        var amount = "N" + amountDecimals.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new Dictionary<string, string>
        {
            ["totDnAmt"] = amount,
            ["balAmt"] = amount,
            ["clsAmt"] = amount,
            ["creditAmt"] = amount,
            ["dcAmt"] = amount,
        };
    }
}
