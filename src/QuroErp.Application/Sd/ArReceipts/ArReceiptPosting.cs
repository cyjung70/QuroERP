using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Sd.ArReceipts;
using QuroErp.Domain.Sd.ArReceipts;

namespace QuroErp.Application.Sd.ArReceipts;

/// <summary>
/// ReceiptPosted / ReceiptReversed with the receipt as stored (posting-events.md): TotalAmt is the amount received, and each line the
/// sales invoice it clears with its amount, discount and exchange difference in the base currency.
/// </summary>
internal static class ArReceiptPosting
{
    public static PostingEvent Event(string eventType, ArReceiptDto receipt, DateOnly eventDt) =>
        new(eventType, ArReceiptRules.NumberFormat.Prefix, receipt.Id, receipt.ClsArNo, eventDt, new PostingPayload(
            receipt.CustomerId, receipt.CurrencyCode, receipt.ExchangeRate, null, null, receipt.ReceiveAmt, null,
            [.. receipt.Lines.Select(l => new PostingLine(
                l.Seq, null, l.SalesInvoiceId, null, null, l.ClsAmt, DcAmt: l.DcAmt, FxDiffBaseAmt: l.FxDiffBaseAmt))],
            []));
}
