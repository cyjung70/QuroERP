using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Sd.ArReceipts;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.ArReceipts;

namespace QuroErp.Application.Sd.ArReceipts;

/// <summary>
/// ReceiptPosted / ReceiptReversed with the receipt as stored (posting-events.md): TotalAmt is the amount received, and each line the
/// sales invoice it clears with its amount, discount and exchange difference in the base currency.
/// <para>
/// 5.1: each clearing line is a SETTLEMENT line whose source is the invoice it clears; the amount received but not applied is one
/// more SETTLEMENT line of the receipt itself, so the SETTLEMENT lines add up to the amount received. A discount is a
/// CASH_DISCOUNT line and an exchange difference an FX_DIFF line (base currency only, Amt 0) of the invoice.
/// </para>
/// </summary>
internal static class ArReceiptPosting
{
    public static PostingEvent Event(string eventType, ArReceiptDto receipt, DateOnly eventDt)
    {
        var self = new PostingSource(ArReceiptRules.NumberFormat.Prefix, receipt.Id, receipt.ClsArNo);
        PostingSource Invoice(ArReceiptLineDto l) => new(DocType(l.DnNo), l.SalesInvoiceId, l.DnNo);
        List<PostingLine> lines = [.. receipt.Lines.Select(l => new PostingLine(
            l.Seq, null, l.SalesInvoiceId, null, null, l.ClsAmt, DcAmt: l.DcAmt, FxDiffBaseAmt: l.FxDiffBaseAmt)
        {
            TxItem = PostingTxItems.Settlement,
        }.From(Invoice(l)))];
        var seq = PostingLines.NextSeq(lines);
        if (receipt.UnappliedAmt != 0)
        {
            lines.Add(new PostingLine(seq++, null, null, null, null, receipt.UnappliedAmt) { TxItem = PostingTxItems.Settlement }.From(self));
        }
        foreach (var l in receipt.Lines.Where(l => l.DcAmt != 0))
        {
            lines.Add(new PostingLine(seq++, null, l.SalesInvoiceId, null, null, l.DcAmt) { TxItem = PostingTxItems.CashDiscount }.From(Invoice(l)));
        }
        foreach (var l in receipt.Lines.Where(l => l.FxDiffBaseAmt != 0))
        {
            lines.Add(new PostingLine(seq++, null, l.SalesInvoiceId, null, null, 0m)
            {
                TxItem = PostingTxItems.FxDiff,
                BaseAmt = l.FxDiffBaseAmt,
            }.From(Invoice(l)));
        }
        return new(eventType, self.DocType, receipt.Id, receipt.ClsArNo, eventDt, new PostingPayload(
            receipt.CustomerId, receipt.CurrencyCode, receipt.ExchangeRate, null, null, receipt.ReceiveAmt, null, lines, []));
    }

    // A receipt clears sales invoices; a Credit Memo number has its own prefix
    private static string DocType(string dnNo) =>
        dnNo.StartsWith(DocumentNumberFormat.CreditMemo.Prefix, StringComparison.Ordinal)
            ? DocumentNumberFormat.CreditMemo.Prefix
            : DocumentNumberFormat.SalesInvoice.Prefix;
}
