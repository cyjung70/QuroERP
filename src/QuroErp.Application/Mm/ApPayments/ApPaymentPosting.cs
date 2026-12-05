using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Mm.ApPayments;
using QuroErp.Domain.Mm.ApPayments;

namespace QuroErp.Application.Mm.ApPayments;

/// <summary>
/// PaymentPosted / PaymentReversed with the payment as stored (posting-events.md): TotalAmt is the amount paid, and each line the
/// supplier invoice or Debit Memo it clears with its amount and exchange difference in the base currency.
/// </summary>
internal static class ApPaymentPosting
{
    public static PostingEvent Event(string eventType, ApPaymentDto payment, DateOnly eventDt) =>
        new(eventType, ApPaymentRules.NumberFormat.Prefix, payment.Id, payment.ClsApNo, eventDt, new PostingPayload(
            payment.VendorId, payment.CurrencyCode, payment.ExchangeRate, null, null, payment.PayAmt, null,
            [.. payment.Lines.Select(l => new PostingLine(
                l.Seq, null, l.SupplierInvoiceId, null, null, l.ClsAmt, FxDiffBaseAmt: l.FxDiffBaseAmt))],
            []));
}
