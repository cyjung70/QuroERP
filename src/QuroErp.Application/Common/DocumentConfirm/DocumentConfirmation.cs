using System.Data;
using System.Globalization;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Common.DocumentConfirm;

/// <summary>
/// What the confirm API of the four documents shares (document-state.md 3): the already confirmed check (BC-BR-605) and the bulk
/// confirmation, which runs each document on its own and turns its failure into a result (BC-BR-606).
/// </summary>
public static class DocumentConfirmation
{
    /// <summary>A required value is missing. Arg: field name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>BC-BR-605: only a draft is confirmed.</summary>
    /// <exception cref="ConflictException">409 BC-E-601 with the document number for a confirmed document.</exception>
    public static void EnsureDraft(string confirmStatus, string docNo)
    {
        if (!DocumentConfirmStatus.IsDraft(confirmStatus))
        {
            throw new ConflictException(DocumentConfirmStatus.AlreadyConfirmedCode, docNo);
        }
    }

    /// <summary>BC-BR-608: only a confirmed document is unconfirmed.</summary>
    /// <exception cref="ConflictException">409 BC-E-602 with the document number for a draft.</exception>
    public static void EnsureConfirmed(string confirmStatus, string docNo)
    {
        if (DocumentConfirmStatus.IsDraft(confirmStatus))
        {
            throw new ConflictException(DocumentConfirmStatus.DraftCode, docNo);
        }
    }

    /// <summary>
    /// The checks of an unconfirmation (document-state.md 4) on the locked header, before anything is written: a confirmed document
    /// (BC-BR-608), no next-stage document, drafts included (BC-BR-607), and the inventory month of the document date open
    /// (BC-BR-608). The stock checks of the reversal itself are the inventory's.
    /// </summary>
    /// <exception cref="ConflictException">409 BC-E-602 for a draft.</exception>
    /// <exception cref="DomainException">BC-E-603 with the next document's type and number; MM-E-002 for a closed month.</exception>
    public static async Task EnsureUnconfirmableAsync(
        this IDocumentConfirmRepository repository, ConfirmableDocument document, long id, string confirmStatus, string docNo,
        DateOnly documentDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        EnsureConfirmed(confirmStatus, docNo);
        DocumentConfirmStatus.EnsureNoNextStage(
            await repository.FindNextDocumentAsync(document, id, companyId, transaction, cancellationToken));
        InventoryClosing.EnsureOpen(await repository.FindCloseYearMonthAsync(companyId, transaction, cancellationToken), documentDt);
    }

    /// <summary>
    /// BC-BR-610: the canUnconfirm of a read, the same conditions as <see cref="EnsureUnconfirmableAsync"/>. A draft asks nothing more.
    /// </summary>
    public static async Task<bool> CanUnconfirmAsync(
        this IDocumentConfirmRepository repository, ConfirmableDocument document, long id, string confirmStatus, DateOnly documentDt,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (confirmStatus != DocumentConfirmStatus.Confirmed)
        {
            return false;
        }
        var next = await repository.FindNextDocumentAsync(document, id, companyId, transaction, cancellationToken);
        var closeYearMonth = await repository.FindCloseYearMonthAsync(companyId, transaction, cancellationToken);
        return DocumentConfirmStatus.CanUnconfirm(confirmStatus, next, documentDt, InventoryClosing.LastClosedMonthEnd(closeYearMonth));
    }

    /// <summary>
    /// BC-BR-606: confirms the items one by one with <paramref name="confirm"/>, which runs one document in its own transaction. The
    /// warning answer it gets is true with confirmWarnings, else null so a warning is returned instead of confirmed. A failure
    /// becomes that item's result; the other items go on.
    /// </summary>
    /// <exception cref="BadRequestException">400 BC-E-605 above 200 items; Common-E-005 without items.</exception>
    public static async Task<ConfirmDocumentsResponse> ConfirmManyAsync(
        ConfirmDocumentsRequest request, Func<ConfirmDocumentItem, bool?, Task> confirm)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(confirm);
        var items = request.Items ?? throw new BadRequestException(RequiredCode, "items");
        if (!DocumentConfirmStatus.WithinBatchLimit(items.Count))
        {
            throw new BadRequestException(DocumentConfirmStatus.BatchLimitCode, DocumentConfirmStatus.BatchLimit);
        }
        bool? answer = request.ConfirmWarnings ? true : null;
        var results = new List<ConfirmDocumentResult>(items.Count);
        foreach (var item in items)
        {
            try
            {
                await confirm(item, answer);
                results.Add(new ConfirmDocumentResult(item.Id, true));
            }
            catch (Exception e) when (Failure(item.Id, e) is { } failed)
            {
                results.Add(failed);
            }
        }
        return new ConfirmDocumentsResponse(results);
    }

    /// <summary>
    /// The result of a document whose confirmation threw <paramref name="exception"/>, with the code the single confirm would answer;
    /// null for an exception the API does not map (it goes on as a 500).
    /// </summary>
    public static ConfirmDocumentResult? Failure(long id, Exception exception) => exception switch
    {
        ConfirmationRequiredException w => new(id, false, w.Code, Text(w.Args), Warnings: [new ApiWarning(w.Code, Text(w.Args))]),
        FieldErrorsException f => new(
            id, false, f.Code, Text(f.Args), [.. f.Errors.Select(e => new FieldErrorDto(e.Row, e.Field, e.Value, e.Code, e.Args))]),
        DomainException d => new(id, false, d.Code, Text(d.Args)),
        RowErrorsException r => new(id, false, r.Code, Text(r.Args), [.. r.Errors.Select(FieldError).OfType<FieldErrorDto>()]),
        BadRequestException b => new(id, false, b.Code, Text(b.Args)),
        ConflictException c => new(id, false, c.Code, Text(c.Args)),
        NotFoundException n => new(id, false, n.Code, Text(n.Args)),
        ForbiddenException f => new(id, false, f.Code, Text(f.Args)),
        ConcurrencyException => new(id, false, ConcurrencyException.Code, []),
        _ => null,
    };

    private static FieldErrorDto? FieldError(object error) => error switch
    {
        FieldErrorDto e => e,
        ShipmentFieldErrorDto e => new FieldErrorDto(e.Row, e.Column, e.Value, e.Reason, e.Args),
        _ => null,
    };

    private static string[] Text(IEnumerable<object> args) =>
        [.. args.Select(a => Convert.ToString(a, CultureInfo.InvariantCulture) ?? string.Empty)];
}
