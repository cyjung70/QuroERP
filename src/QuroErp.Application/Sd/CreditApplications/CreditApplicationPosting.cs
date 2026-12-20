using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Domain.Common;

namespace QuroErp.Application.Sd.CreditApplications;

/// <summary>
/// ClearingPosted / ClearingReversed: the Credit Memo application of one path to a sales invoice as stored (posting-events.md). It
/// has no number of its own, so the event names the invoice (DN). TotalAmt is the path's applied total; each line names the
/// Credit Memo it takes credit from, with the amount and the exchange difference in the base currency.
/// <para>
/// 5.1: each line is a SETTLEMENT line whose source is the Credit Memo, at the invoice's exchange rate; an exchange difference is an
/// FX_DIFF line (base currency only, Amt 0) of the Credit Memo.
/// </para>
/// </summary>
internal static class CreditApplicationPosting
{
    /// <summary>The event of an application with lines; null when the path has none.</summary>
    public static PostingEvent? Event(string eventType, CreditApplicationDto application, decimal invoiceExchangeRate)
    {
        if (application.Lines.Count == 0 || application.ClsDt is not { } clsDt)
        {
            return null;
        }
        static PostingSource Memo(CreditApplicationLineDto l) => new(DocumentNumberFormat.CreditMemo.Prefix, l.CreditMemoId, l.CmNo);
        List<PostingLine> lines = [.. application.Lines.Select((l, i) => new PostingLine(
            i + 1, null, l.CreditMemoId, null, null, l.ClsAmt, FxDiffBaseAmt: l.FxDiffBaseAmt)
        {
            TxItem = PostingTxItems.Settlement,
        }.From(Memo(l)))];
        var seq = PostingLines.NextSeq(lines);
        foreach (var l in application.Lines.Where(l => l.FxDiffBaseAmt != 0))
        {
            lines.Add(new PostingLine(seq++, null, l.CreditMemoId, null, null, 0m)
            {
                TxItem = PostingTxItems.FxDiff,
                BaseAmt = l.FxDiffBaseAmt,
            }.From(Memo(l)));
        }
        return new(eventType, DocumentNumberFormat.SalesInvoice.Prefix, application.SalesInvoiceId, application.DnNo, clsDt, new PostingPayload(
            application.CustomerId, application.CurrencyCode, invoiceExchangeRate, null, null, application.TotalAmt, null, lines, []));
    }
}
