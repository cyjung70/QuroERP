using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Mm.ApPayments;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.ApPayments;

namespace QuroErp.Application.Mm.ApPayments;

/// <summary>
/// PaymentPosted / PaymentReversed with the payment as stored (posting-events.md): TotalAmt is the amount paid, and each line the
/// supplier invoice or Debit Memo it clears with its amount and exchange difference in the base currency.
/// <para>
/// 5.1: each clearing line is a SETTLEMENT line whose source is the invoice it clears; the amount paid but not applied is one more
/// SETTLEMENT line of the payment itself, so the SETTLEMENT lines add up to the amount paid. An exchange difference is an FX_DIFF
/// line (base currency only, Amt 0) of the invoice.
/// </para>
/// </summary>
internal static class ApPaymentPosting
{
    public static PostingEvent Event(string eventType, ApPaymentDto payment, DateOnly eventDt)
    {
        var self = new PostingSource(ApPaymentRules.NumberFormat.Prefix, payment.Id, payment.ClsApNo);
        var invoiceType = DocumentNumberFormat.SupplierInvoice.Prefix;
        List<PostingLine> lines = [.. payment.Lines.Select(l => new PostingLine(
            l.Seq, null, l.SupplierInvoiceId, null, null, l.ClsAmt, FxDiffBaseAmt: l.FxDiffBaseAmt)
        {
            TxItem = PostingTxItems.Settlement,
        }.From(new PostingSource(invoiceType, l.SupplierInvoiceId, l.InvoiceNo)))];
        var seq = PostingLines.NextSeq(lines);
        if (payment.UnappliedAmt != 0)
        {
            lines.Add(new PostingLine(seq++, null, null, null, null, payment.UnappliedAmt) { TxItem = PostingTxItems.Settlement }.From(self));
        }
        foreach (var l in payment.Lines.Where(l => l.FxDiffBaseAmt != 0))
        {
            lines.Add(new PostingLine(seq++, null, l.SupplierInvoiceId, null, null, 0m)
            {
                TxItem = PostingTxItems.FxDiff,
                BaseAmt = l.FxDiffBaseAmt,
            }.From(new PostingSource(invoiceType, l.SupplierInvoiceId, l.InvoiceNo)));
        }
        return new(eventType, self.DocType, payment.Id, payment.ClsApNo, eventDt, new PostingPayload(
            payment.VendorId, payment.CurrencyCode, payment.ExchangeRate, null, null, payment.PayAmt, null, lines, []));
    }
}
