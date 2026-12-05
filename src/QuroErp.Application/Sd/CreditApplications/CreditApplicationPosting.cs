using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Domain.Common;

namespace QuroErp.Application.Sd.CreditApplications;

/// <summary>
/// ClearingPosted / ClearingReversed: the Credit Memo application of one path to a sales invoice as stored (posting-events.md). It
/// has no number of its own, so the event names the invoice (DN). TotalAmt is the path's applied total; each line names the
/// Credit Memo it takes credit from, with the amount and the exchange difference in the base currency.
/// </summary>
internal static class CreditApplicationPosting
{
    /// <summary>The event of an application with lines; null when the path has none.</summary>
    public static PostingEvent? Event(string eventType, CreditApplicationDto application) =>
        application.Lines.Count == 0 || application.ClsDt is not { } clsDt
            ? null
            : new(eventType, DocumentNumberFormat.SalesInvoice.Prefix, application.SalesInvoiceId, application.DnNo, clsDt, new PostingPayload(
                application.CustomerId, application.CurrencyCode, null, null, null, application.TotalAmt, null,
                [.. application.Lines.Select((l, i) => new PostingLine(
                    i + 1, null, l.CreditMemoId, null, null, l.ClsAmt, FxDiffBaseAmt: l.FxDiffBaseAmt))],
                []));
}
