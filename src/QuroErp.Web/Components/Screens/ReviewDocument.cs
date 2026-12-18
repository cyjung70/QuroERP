using QuroErp.Contracts.Common;

namespace QuroErp.Web.Components.Screens;

/// <summary>
/// A document row of the review grid (review-grid.md 2): one draft or confirmed document per row. The list API gives the number,
/// date, partner, currency, total and confirm status; the document read gives the version, <see cref="CanUnconfirm"/> and the
/// editable header fields (<see cref="ApplyDetail"/>), read when the row is selected or before it is sent.
/// </summary>
public abstract class ReviewDocument
{
    /// <summary>Header id.</summary>
    public long Id { get; set; }

    /// <summary>
    /// The check column: the documents of a bulk confirmation. Screen state, never saved (review-grid.md 2). A check column needs a
    /// property of the row until the grid has a screen-state column (TODO(QuroGrid-G4)).
    /// </summary>
    public bool Selected { get; set; }

    /// <summary><see cref="ReviewConfirmStatus.Draft"/> or <see cref="ReviewConfirmStatus.Confirmed"/> (document-state.md 1).</summary>
    public string ConfirmStatus { get; set; } = ReviewConfirmStatus.Draft;

    public string DocNo { get; set; } = "";

    public DateOnly? DocDt { get; set; }

    public string? PartnerName { get; set; }

    public string? CurrencyCode { get; set; }

    public decimal? TotalAmt { get; set; }

    /// <summary>The document read is here: <see cref="Version"/>, <see cref="CanUnconfirm"/> and the header fields are its values.</summary>
    public bool DetailLoaded { get; protected set; }

    /// <summary>The updatedAt of the document read, the version a confirm, an unconfirm and a save send (document-state.md 3).</summary>
    public DateTimeOffset? Version { get; protected set; }

    /// <summary>The read's canUnconfirm (BC-BR-610): the screen never works it out itself.</summary>
    public bool CanUnconfirm { get; protected set; }

    public bool IsDraft => ConfirmStatus == ReviewConfirmStatus.Draft;

    /// <summary>
    /// Puts the editable header fields of the document read on the row, which also drops unsaved header changes. The frame calls
    /// it when no header field of the row was changed.
    /// </summary>
    public abstract void ApplyDetail();

    /// <summary>The document must be read again (after a confirm: its version and line ids change).</summary>
    public void ForgetDetail() => DetailLoaded = false;

    /// <summary>Keeps what the document read says about the whole document; the subclass keeps the read itself for its fields.</summary>
    protected void SetRead(DateTimeOffset version, bool canUnconfirm, string confirmStatus, decimal? totalAmt)
    {
        Version = version;
        CanUnconfirm = canUnconfirm;
        ConfirmStatus = confirmStatus;
        TotalAmt = totalAmt;
        DetailLoaded = true;
    }
}

/// <summary>The confirm status codes (Major CONFIRM_STATUS, document-state.md 1).</summary>
public static class ReviewConfirmStatus
{
    public const string Draft = "DR";
    public const string Confirmed = "CF";

    /// <summary>Resource key of the status chip text (review-grid.md 2).</summary>
    public static string LabelKey(string? status) => $"Common.ConfirmStatus.{status}";
}

/// <summary>The search conditions of a review grid (review-grid.md 1): document date period, partner name and confirm status.</summary>
/// <param name="ConfirmStatus">DR or CF; null for both.</param>
public sealed record ReviewSearch(DateOnly? FromDt, DateOnly? ToDt, string? PartnerName, string? ConfirmStatus);

/// <summary>Why the unconfirm command is disabled (review-grid.md 5), as a resource key; null when it is enabled.</summary>
public static class ReviewUnconfirm
{
    public const string SelectOneKey = "Common.Review.UnconfirmSelectOne";
    public const string DraftKey = "Common.Review.UnconfirmDraft";
    public const string BlockedKey = "Common.Review.UnconfirmBlocked";

    /// <summary>
    /// Enabled only for one selected confirmed document whose read says canUnconfirm (BC-BR-610). A document not read yet is blocked
    /// until its read arrives.
    /// </summary>
    public static string? ReasonKey(ReviewDocument? selected) => selected switch
    {
        null => SelectOneKey,
        { IsDraft: true } => DraftKey,
        { DetailLoaded: true, CanUnconfirm: true } => null,
        _ => BlockedKey,
    };
}

/// <summary>
/// What one round of a bulk confirmation came to (review-grid.md 4, BC-BR-606): the documents confirmed, the ones that failed with
/// their result, and the ones left only with warnings to answer.
/// </summary>
public sealed class ReviewConfirmOutcome
{
    public List<long> Confirmed { get; } = [];

    public List<ConfirmDocumentResult> Failed { get; } = [];

    public List<ConfirmDocumentResult> Warned { get; } = [];

    /// <summary>Sorts the results of one request. A result with cell errors is a failure even when it has warnings too.</summary>
    public static ReviewConfirmOutcome Of(IEnumerable<ConfirmDocumentResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var outcome = new ReviewConfirmOutcome();
        foreach (var result in results)
        {
            if (result.Ok)
            {
                outcome.Confirmed.Add(result.Id);
            }
            else if (result.Warnings is { Count: > 0 } && result.Errors is not { Count: > 0 })
            {
                outcome.Warned.Add(result);
            }
            else
            {
                outcome.Failed.Add(result);
            }
        }
        return outcome;
    }
}
