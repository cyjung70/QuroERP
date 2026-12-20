using System.Data;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.DocumentConfirm;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Contracts.Common;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.Pallets;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Domain.Bc.BusinessPlaces;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.GoodsReceipts;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.Lots;
using QuroErp.Domain.Mm.PurchaseOrders;
using QuroErp.Domain.Mm.Warehouses;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Validation;
using QuroErp.Validation;
using FieldRules = QuroErp.Validation.DocumentRules;

namespace QuroErp.Application.Mm.GoodsReceipts;

/// <summary>
/// Goods receipts (MM-UC-004): list, find, save, delete and the PO lines to import. One save is one transaction: header, lines,
/// number, PO received qty and status, stock movements, Lots and their attributes, Pallets and standard purchase prices
/// (goods-receipt.md "기본 흐름" 5, MM-BR-353, MM-BR-364, MM-BR-910). Every write locks the header row and checks updatedAt (409).
/// The receipt makes no payable; the supplier invoice matches its lines.
/// </summary>
public sealed class GoodsReceiptService(
    IGoodsReceiptRepository receipts,
    ITaxRepository taxes,
    ITaxRateProvider taxRates,
    ILocalizationRepository localization,
    IExchangeRateRepository exchangeRates,
    IBusinessPlaceRepository businessPlaces,
    IWarehouseRepository warehouseMasters,
    IPalletRepository pallets,
    InventoryService inventory,
    DocumentNumberService numbers,
    IBusinessClock clock,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IPostingEventPublisher posting,
    ICodeExistence codeExistence,
    IDocumentConfirmRepository confirmations)
{
    /// <summary>The goods receipt does not exist. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    public async Task<IReadOnlyList<GoodsReceiptSummaryDto>> SearchAsync(GoodsReceiptSearchQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await receipts.SearchAsync(query, GoodsReceiptRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new GoodsReceiptSummaryDto(
            r.Id, r.GrNo, GoodsReceiptRules.StatusOf(r.TotGrAmt, r.AnyInvoiced, r.AllInvoiced), r.GrDt, r.VendorId, r.VendorName,
            r.CurrencyCode, r.TotGrAmt, r.ConfirmStatus))];
    }

    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<GoodsReceiptDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>MM-BR-113: PO lines of the vendor the receipt can import.</summary>
    public Task<IReadOnlyList<OpenPoLineDto>> OpenPoLinesAsync(long vendorId, CancellationToken cancellationToken) =>
        OpenPoLinesAsync(vendorId, null, null, cancellationToken);

    /// <summary>
    /// MM-BR-113: PO lines the receipt can import, of the vendor or, for the PDA, of the order with this PO number (MM-BR-920).
    /// With itemId only the order's lines of that scanned item (MM-BR-923).
    /// </summary>
    /// <exception cref="BadRequestException">Common-E-005 without vendorId or poNo.</exception>
    /// <exception cref="DomainException">
    /// MM-E-923 for an unknown PO number or an item with no remaining line on the order; MM-E-024 for an order that is not
    /// approved or partly received, or of another vendor.
    /// </exception>
    public async Task<IReadOnlyList<OpenPoLineDto>> OpenPoLinesAsync(
        long? vendorId, string? poNo, long? itemId, CancellationToken cancellationToken)
    {
        var no = string.IsNullOrWhiteSpace(poNo) ? null : poNo.Trim().ToUpperInvariant();
        if (no is null && vendorId is null)
        {
            throw new BadRequestException(GoodsReceiptRules.RequiredCode, nameof(OpenPoLineDto.VendorId));
        }
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        IReadOnlyList<OpenPoLineDto> lines;
        if (no is null)
        {
            lines = await receipts.FindOpenPoLinesAsync(vendorId, null, companyContext.CompanyId, uow.Transaction, cancellationToken);
        }
        else
        {
            var po = await receipts.FindPdaPoAsync(no, itemId, companyContext.CompanyId, uow.Transaction, cancellationToken);
            GoodsReceiptRules.EnsurePdaPo(no, po is not null, po?.Status, po?.VendorId, vendorId);
            lines = await receipts.FindOpenPoLinesAsync(null, no, companyContext.CompanyId, uow.Transaction, cancellationToken);
            if (itemId is { } id)
            {
                GoodsReceiptRules.EnsureItemOnPo(id, po!.ItemCd, lines.Select(l => l.ItemId));
                lines = [.. lines.Where(l => l.ItemId == id)];
            }
        }
        await uow.CommitAsync(cancellationToken);
        return lines;
    }

    /// <summary>
    /// Saves a new receipt with the next GR number of the receipt date's month (MM-BR-106) and receives its stock. With draft: true it
    /// is a draft (BC-BR-601, BC-BR-602, BC-BR-604): only the receipt is written, without stock, Lots, Pallets, PO received qty,
    /// standard prices or posting event, and the required values and the over-receipt question wait for its confirmation.
    /// </summary>
    /// <exception cref="DomainException">
    /// MM-E-101, 102, 103, 115, 161, 703, 710, MM-E-024; the inventory checks (MM-E-001, 002, 009, 010, 352, 356); Common-E-005,
    /// Common-E-006; BC-E-412, BC-E-513.
    /// </exception>
    /// <exception cref="ConfirmationRequiredException">MM-W-102 in WARN mode until confirmOverReceipt is true (MM-BR-102).</exception>
    /// <exception cref="BadRequestException">400 BC-E-321 when there is no default business place.</exception>
    public async Task<GoodsReceiptDto> CreateAsync(SaveGoodsReceiptRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await codeExistence.EnsureValidAsync(FieldRules.GoodsReceiptRules.Set, request, request.Lines, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var confirmStatus = DocumentConfirmStatus.OfCreate(request.Draft);
        var draft = DocumentConfirmStatus.IsDraft(confirmStatus);
        var save = await PrepareAsync(request, stored: null, storedLines: [], draft, user, transaction, cancellationToken);
        // BC-BR-321: a new document belongs to the default business place; the screen does not choose it
        var businessPlaceId = await businessPlaces.FindDefaultIdAsync(companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new BadRequestException(BusinessPlaceRules.NotFoundCode);
        // document-state.md 2: the number is given at creation; a draft without a receipt date takes the company's today
        var grNo = await numbers.NextAsync(DocumentNumberFormat.GoodsReceipt, request.GrDt ?? clock.Today(), user, transaction, cancellationToken);
        var id = await receipts.InsertAsync(
            grNo, businessPlaceId, save.Write, user, companyContext.CompanyId, transaction, cancellationToken, confirmStatus);
        if (draft)
        {
            // BC-BR-602: a draft writes no stock, Lot, Pallet, PO qty or posting event
            var drafted = await ReadAsync(id, transaction, cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return drafted;
        }
        await ApplyAsync(id, grNo, save, edit: false, user, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        var moved = inventory.TakeWritten(transaction);
        await posting.PublishAllAsync(
            [GoodsReceiptPosting.Event(PostingEventTypes.GoodsReceiptPosted, dto, Dated(dto.GrDt), moved.Posted)], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Changes the reference number, remarks and default warehouse, adds lines, deletes the lines left out (MM-BR-107) and
    /// changes the Lot attributes of saved lines (MM-BR-364). A deleted line takes back its stock and PO received qty and closes
    /// its Pallets (MM-BR-108, MM-BR-111, MM-BR-911). An invoiced or returned receipt takes Lot attribute changes only (MM-BR-104).
    /// </summary>
    /// <exception cref="DomainException">MM-E-104, 107, 116, 117, 911 and the checks of <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConfirmationRequiredException">MM-W-102 as on <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConcurrencyException">updatedAt is missing or differs, or a line id is not one of this receipt.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<GoodsReceiptDto> UpdateAsync(
        long id, SaveGoodsReceiptRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var row = await LockAsync(id, request.UpdatedAt ?? default, transaction, cancellationToken);
        // After the lock: a row of another company is 404 before its values are checked (TASK-CORE-102)
        await codeExistence.EnsureValidAsync(FieldRules.GoodsReceiptRules.Set, request, request.Lines, cancellationToken);
        var lines = await receipts.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        if (DocumentConfirmStatus.IsDraft(row.ConfirmStatus))
        {
            // BC-BR-602, BC-BR-604: a draft takes its changes with the draft checks and writes only itself
            var draftSave = await PrepareAsync(request, row, lines, draft: true, user, transaction, cancellationToken);
            if (!await receipts.UpdateAsync(
                    id, draftSave.Write, [.. draftSave.Deleted.Select(l => l.Id)], row.UpdatedAt, user, companyContext.CompanyId, transaction,
                    cancellationToken))
            {
                throw new ConcurrencyException();
            }
            var drafted = await ReadAsync(id, transaction, cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return drafted;
        }
        if (GoodsReceiptRules.IsLocked(lines.Select(l => l.ToStored())))
        {
            await UpdateLotAttributesAsync(row, lines, request, user, transaction, cancellationToken);
            var updated = await ReadAsync(id, transaction, cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return updated;
        }
        var before = await ReadAsync(id, transaction, cancellationToken);
        var save = await PrepareAsync(request, row, lines, draft: false, user, transaction, cancellationToken);
        // MM-BR-601: an edit closes the Pallets of its deleted lines on the receipt's own date
        await ReleaseDeletedLinesAsync(row.GrNo, save, Dated(row.GrDt), transaction, user, cancellationToken);
        if (!await receipts.UpdateAsync(
                id, save.Write, [.. save.Deleted.Select(l => l.Id)], row.UpdatedAt, user, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await ApplyAsync(id, row.GrNo, save, edit: true, user, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        // posting-events.md: the receipt as it was is reversed, then the receipt as saved is posted
        var moved = inventory.TakeWritten(transaction);
        await posting.PublishAllAsync(
            [
                GoodsReceiptPosting.Event(PostingEventTypes.GoodsReceiptReversed, before, PostingEvents.ReversalDt(moved.Reversals, Dated(before.GrDt)), moved.Reversals),
                GoodsReceiptPosting.Event(PostingEventTypes.GoodsReceiptPosted, dto, Dated(dto.GrDt), moved.Posted),
            ], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Deletes the receipt; every line takes back its stock and PO received qty and closes its Pallets (MM-BR-108, MM-BR-109,
    /// MM-BR-111, MM-BR-911).
    /// </summary>
    /// <exception cref="DomainException">
    /// MM-E-104; MM-E-911 when a Pallet was moved, shipped, split, merged or adjusted; the inventory checks of a decrease
    /// (MM-E-001, 002, 009, 010, 356).
    /// </exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var row = await LockAsync(id, updatedAt, transaction, cancellationToken);
        if (DocumentConfirmStatus.IsDraft(row.ConfirmStatus))
        {
            // document-state.md 2: a draft moved nothing, so it is just deleted with its lines
            if (!await receipts.DeleteAsync(id, updatedAt, companyContext.CompanyId, transaction, cancellationToken))
            {
                throw new ConcurrencyException();
            }
            await uow.CommitAsync(cancellationToken);
            return;
        }
        var lines = await receipts.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        GoodsReceiptRules.EnsureEditable(row.GrNo, lines.Select(l => l.ToStored()));
        var before = await ReadAsync(id, transaction, cancellationToken);
        var poLines = await LockPoLinesAsync(lines.Select(l => l.PurchaseOrderLineId), transaction, cancellationToken);
        var save = new PreparedSave(new GoodsReceiptWrite(Header(row), new(0, 0, 0, 0), []), [], lines, poLines, BaseCurrencyCode: "");
        await ReleaseDeletedLinesAsync(row.GrNo, save, ReversalDt(save.Write.Header), transaction, user, cancellationToken);
        await ApplyAsync(id, row.GrNo, save, edit: false, user, transaction, cancellationToken);
        if (!await receipts.DeleteAsync(id, updatedAt, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var moved = inventory.TakeWritten(transaction);
        await posting.PublishAllAsync(
            [GoodsReceiptPosting.Event(PostingEventTypes.GoodsReceiptReversed, before, PostingEvents.ReversalDt(moved.Reversals, Dated(before.GrDt)), moved.Reversals)],
            user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Confirms a draft receipt (document-state.md 3, BC-BR-605). Its saved values go through every check of a screen save (required
    /// values, PO remaining qty, warehouses, stock, closed month), then one transaction writes its lines again as a new receipt's,
    /// receives the stock with its Lots and Pallets, adds the PO received qty, sets the standard prices, writes the posting event and
    /// sets it CF with confirmed_at and confirmed_by. The number stays; the lines get new ids. A failed check changes nothing.
    /// </summary>
    /// <exception cref="ConflictException">409 BC-E-601 for a confirmed receipt.</exception>
    /// <exception cref="DomainException">The checks of <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConfirmationRequiredException">MM-W-102 in WARN mode until confirmOverReceipt is true (MM-BR-102).</exception>
    /// <exception cref="ConcurrencyException">The version differs from the stored updatedAt.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<GoodsReceiptDto> ConfirmAsync(long id, ConfirmGoodsReceiptRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        // BC-BR-605: the status comes before the version, so the same request again is 409 BC-E-601 (BC-TS-010)
        var row = await LockedAsync(id, transaction, cancellationToken);
        DocumentConfirmation.EnsureDraft(row.ConfirmStatus, row.GrNo);
        EnsureVersion(row, request.Version);
        var storedLines = await receipts.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        // BC-BR-605: the draft's saved values as a screen would send them for a new receipt, checked as a confirmed save
        var confirm = new SaveGoodsReceiptRequest(
            row.VendorId, row.GrDt, row.WarehouseId, row.RefNo, row.Remarks, row.CurrencyCode, row.ExchangeRate,
            [.. storedLines.OrderBy(l => l.Seq).Select(l => new SaveGoodsReceiptLineRequest(
                null, l.ItemId, l.ItemName, l.WarehouseId, l.GrQty, l.GrPrc, l.TaxCodeId > 0 ? l.TaxCodeId : null, l.Deductible,
                l.PurchaseOrderLineId, l.LocationId, l.SupplierLotNo, l.MfgDt, l.ExpiryDt, l.PalletQty))],
            row.UpdatedAt, request.ConfirmOverReceipt, row.TaxIncluded);
        await codeExistence.EnsureValidAsync(FieldRules.GoodsReceiptRules.Set, confirm, confirm.Lines, cancellationToken);
        var save = await PrepareAsync(confirm, stored: null, storedLines: [], draft: false, user, transaction, cancellationToken);
        // The draft lines moved nothing; they are written again as the new lines of the confirmed receipt
        if (!await receipts.UpdateAsync(
                id, save.Write, [.. storedLines.Select(l => l.Id)], row.UpdatedAt, user, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await ApplyAsync(id, row.GrNo, save, edit: false, user, transaction, cancellationToken);
        if (!await confirmations.MarkConfirmedAsync(ConfirmableDocument.GoodsReceipt, id, user, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var dto = await ReadAsync(id, transaction, cancellationToken);
        // posting-events.md 5: the event is written when the receipt is confirmed
        var moved = inventory.TakeWritten(transaction);
        await posting.PublishAllAsync(
            [GoodsReceiptPosting.Event(PostingEventTypes.GoodsReceiptPosted, dto, Dated(dto.GrDt), moved.Posted)], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Confirms several draft receipts, each in its own transaction (BC-BR-606): one that fails stays a draft and the others are
    /// confirmed. Without confirmWarnings a receipt with a warning to answer stays a draft and returns it.
    /// </summary>
    /// <exception cref="BadRequestException">400 BC-E-605 above 200 items.</exception>
    public Task<ConfirmDocumentsResponse> ConfirmManyAsync(ConfirmDocumentsRequest request, string user, CancellationToken cancellationToken) =>
        DocumentConfirmation.ConfirmManyAsync(
            request, (item, answer) => ConfirmAsync(item.Id, new ConfirmGoodsReceiptRequest(item.Version, answer), user, cancellationToken));

    /// <summary>
    /// Takes a confirmed receipt back to a draft (document-state.md 4, BC-BR-607, BC-BR-608): one transaction closes its Pallets,
    /// reverses its stock on the receipt's own dates, gives back the PO received qty, writes the reversal event and sets it DR with
    /// confirmed_at and confirmed_by cleared. The receipt and its lines stay and can be changed again. The reversal takes stock out,
    /// so it is checked like an issue (negative stock, MM-BR-602).
    /// </summary>
    /// <exception cref="ConflictException">409 BC-E-602 for a draft.</exception>
    /// <exception cref="DomainException">
    /// BC-E-603 with the supplier invoice or vendor return that follows it; MM-E-002 when the receipt date's month is closed;
    /// MM-E-911 when a Pallet was moved, shipped, split, merged or adjusted; the inventory checks of a decrease (MM-E-001, 009, 010, 356).
    /// </exception>
    /// <exception cref="ConcurrencyException">The version differs from the stored updatedAt.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<GoodsReceiptDto> UnconfirmAsync(long id, UnconfirmDocumentRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        // BC-BR-608: the status comes before the version, so the same request again is 409 BC-E-602 (BC-TS-010)
        var row = await LockedAsync(id, transaction, cancellationToken);
        DocumentConfirmation.EnsureConfirmed(row.ConfirmStatus, row.GrNo);
        EnsureVersion(row, request.Version);
        await confirmations.EnsureUnconfirmableAsync(
            ConfirmableDocument.GoodsReceipt, id, row.ConfirmStatus, row.GrNo, Dated(row.GrDt), companyContext.CompanyId, transaction, cancellationToken);
        var lines = await receipts.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var before = await ReadAsync(id, transaction, cancellationToken);
        var poLines = await LockPoLinesAsync(lines.Select(l => l.PurchaseOrderLineId), transaction, cancellationToken);
        // Every line is taken back as a deleted line of an edit, but the lines stay: the draft keeps them
        var save = new PreparedSave(new GoodsReceiptWrite(Header(row), new(0, 0, 0, 0), []), [], lines, poLines, BaseCurrencyCode: "");
        await ReleaseDeletedLinesAsync(row.GrNo, save, Dated(row.GrDt), transaction, user, cancellationToken);
        // edit: the reversals are dated the receipt's own dates, so the stock is as if it was never confirmed (BC-BR-608)
        await ApplyAsync(id, row.GrNo, save, edit: true, user, transaction, cancellationToken);
        if (!await confirmations.MarkDraftAsync(ConfirmableDocument.GoodsReceipt, id, user, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        // posting-events.md: the confirmed receipt is reversed
        var moved = inventory.TakeWritten(transaction);
        await posting.PublishAllAsync(
            [GoodsReceiptPosting.Event(PostingEventTypes.GoodsReceiptReversed, before, PostingEvents.ReversalDt(moved.Reversals, Dated(before.GrDt)), moved.Reversals)],
            user, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    private async Task<GoodsReceiptRow> LockAsync(
        long id, DateTimeOffset updatedAt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await LockedAsync(id, transaction, cancellationToken);
        EnsureVersion(row, updatedAt);
        return row;
    }

    // The header locked for update, whatever its version; 404 when it is not this company's
    private async Task<GoodsReceiptRow> LockedAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        return await receipts.FindAsync(id, forUpdate: true, companyContext.CompanyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
    }

    private static void EnsureVersion(GoodsReceiptRow row, DateTimeOffset updatedAt)
    {
        if (!(row.UpdatedAt == updatedAt))
        {
            throw new ConcurrencyException();
        }
    }

    private async Task<IReadOnlyDictionary<long, ReceiptPoLine>> LockPoLinesAsync(
        IEnumerable<long?> purchaseOrderLineIds, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var ids = purchaseOrderLineIds.OfType<long>().Distinct().ToList();
        return ids.Count == 0
            ? new Dictionary<long, ReceiptPoLine>()
            : (await receipts.LockPoLinesAsync(ids, companyContext.CompanyId, transaction, cancellationToken)).ToDictionary(l => l.Id);
    }

    // Applies the defaults (MM-BR-161, MM-BR-703, BC-BR-542), reads the masters, lets the Domain check and compute, and asks
    // the over-receipt question (MM-BR-102)
    private async Task<PreparedSave> PrepareAsync(
        SaveGoodsReceiptRequest request, GoodsReceiptRow? stored, IReadOnlyList<GoodsReceiptLineRow> storedLines, bool draft, string user,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        // BC-BR-604: the receipt date is required, but a draft may leave it empty until its confirmation; the rates and tax rates of
        // such a draft are those of the company's today
        if (!draft)
        {
            DocumentValidation.EnsureRequired(FieldRules.GoodsReceiptRules.Set, request, request.Lines);
        }
        var asOf = request.GrDt ?? clock.Today();
        var vendor = await receipts.FindVendorAsync(request.VendorId, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new DomainException(GoodsReceiptRules.NotFoundCode, request.VendorId);
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var currencies = (await localization.FindCurrenciesAsync(transaction, cancellationToken)).Where(c => c.UseYn);
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        // BC-BR-424: amounts and tax use the MM module rounding mode; HALF_UP when the setting row is missing
        var mm = (await localization.FindDecimalSettingsAsync(companyContext.CompanyId, transaction, cancellationToken)).FirstOrDefault(d => d.Module == DecimalModule.Mm);
        var settings = new GoodsReceiptSettings(
            baseCurrency, company?.TaxCalcMode ?? TaxCalcMode.Document, mm is null ? RoundingMode.HalfUp : Rounding.ParseMode(mm.RoundingMode));

        // MM-BR-107: saved lines come back unchanged with their id, except their Lot attributes (MM-BR-364); the ones left out
        // are deleted
        var storedById = storedLines.ToDictionary(l => l.Id);
        var kept = new List<StoredGoodsReceiptLine>();
        foreach (var line in request.Lines.Where(l => l.Id is not null))
        {
            // A line id of another receipt means the screen is stale
            var saved = storedById.GetValueOrDefault(line.Id!.Value) ?? throw new ConcurrencyException();
            var input = Input(line, saved.WarehouseId, saved.TaxCodeId);
            GoodsReceiptRules.EnsureUnchanged(saved.ToStored(), input);
            kept.Add(saved.ToStored() with { Lot = input.Lot });
        }
        var keptIds = kept.Select(l => l.Id).ToHashSet();
        var deleted = storedLines.Where(l => !keptIds.Contains(l.Id)).ToList();
        var addedRequests = request.Lines.Where(l => l.Id is null).ToList();

        // Lock the orders before reading their received qty, so two receipts of one PO line see each other's (MM-BR-102, 108)
        var poLines = await LockPoLinesAsync(
            addedRequests.Select(l => l.PurchaseOrderLineId).Concat(deleted.Select(l => l.PurchaseOrderLineId)), transaction, cancellationToken);
        var (currencyCode, exchangeRate) = await CurrencyAsync(
            request, asOf, stored, kept.Count, vendor, baseCurrency,
            addedRequests.Select(l => l.PurchaseOrderLineId).OfType<long>().Select(id => poLines.GetValueOrDefault(id)).OfType<ReceiptPoLine>(),
            transaction, cancellationToken);
        var warehouseId = request.WarehouseId ?? stored?.WarehouseId
            ?? await receipts.FindDefaultWarehouseAsync(user, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new DomainException(GoodsReceiptRules.WarehouseCode, 0);
        // BC-BR-549, BC-BR-550: the sent flag, else the saved receipt's, else its orders' (company default when they differ), else the
        // vendor's, else the company default. US is always false
        var country = company?.CountryCode ?? CountryProfiles.Us;
        if (!TaxIncludedRules.Allowed(country, request.TaxIncluded == true))
        {
            throw new BadRequestException(TaxIncludedRules.UsCompanyCode);
        }
        var taxIncluded = TaxIncludedRules.Resolve(
            request.TaxIncluded, stored?.TaxIncluded,
            () => TaxIncludedRules.Default(
                country,
                [.. addedRequests.Select(l => l.PurchaseOrderLineId).OfType<long>().Select(id => poLines.GetValueOrDefault(id))
                    .OfType<ReceiptPoLine>().Select(p => p.TaxIncluded)],
                vendor.TaxIncluded, company?.TaxIncludedDefault ?? false));
        var header = new GoodsReceiptHeader(
            request.VendorId, request.GrDt, warehouseId, Clean(request.RefNo)?.ToUpperInvariant(), Clean(request.Remarks), currencyCode,
            exchangeRate, taxIncluded);
        if (stored is not null)
        {
            GoodsReceiptRules.EnsureHeaderChange(Header(stored), storedLines.Count, header, draft);
            // Saved lines keep their posted stock cost (MM-BR-107, MM-BR-164), so the flag changes only while no line is saved (BC-BR-551)
            if (storedLines.Count > 0 && TaxIncludedRules.ChangeLocked(stored.TaxIncluded, taxIncluded, cleared: true))
            {
                throw new ConflictException(TaxIncludedRules.ClearedCode, stored.GrNo);
            }
        }

        var added = addedRequests.Select(l => Input(l, header.WarehouseId, vendor.TaxCodeId ?? 0)).ToList();
        var warehouseIds = added.Select(l => l.WarehouseId).OfType<long>()
            .Concat(header.WarehouseId == stored?.WarehouseId ? [] : [header.WarehouseId]).Distinct().ToList();
        // MM-BR-710: only the system posts to the consignment warehouse
        WarehouseRules.EnsureUserSelectable(
            warehouseIds.Select(id => (long?)id), await warehouseMasters.FindConsignmentAsync(companyContext.CompanyId, transaction, cancellationToken));
        var masters = new GoodsReceiptMasters(
            await receipts.FindItemTypesAsync([.. added.Select(l => l.ItemId).Distinct()], companyContext.CompanyId, transaction, cancellationToken),
            await receipts.FindUsableWarehousesAsync(warehouseIds, companyContext.CompanyId, transaction, cancellationToken),
            await TaxCodesAsync(kept.Select(l => l.TaxCodeId).Concat(added.Select(l => l.TaxCodeId)), asOf, transaction, cancellationToken),
            poLines,
            await receipts.FindLotManagedItemsAsync(
                [.. kept.Select(l => l.ItemId).Concat(added.Select(l => l.ItemId)).Distinct()], companyContext.CompanyId, transaction, cancellationToken));

        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        var nextSeq = storedLines.Count == 0 ? 1 : storedLines.Max(l => l.Seq) + 1;
        var (lines, totals) = GoodsReceiptRules.Calculate(header, kept, added, nextSeq, masters, settings, rounder, stored?.WarehouseId, draft);
        // BC-BR-604: a draft takes nothing from its orders, so the over-receipt question waits for its confirmation
        if (!draft)
        {
            await AskOverReceiptAsync(request.ConfirmOverReceipt, lines, poLines, deleted, transaction, cancellationToken);
        }
        return new PreparedSave(new GoodsReceiptWrite(header, totals, lines), [.. lines.Where(l => l.Id is null)], deleted, poLines, baseCurrency);
    }

    // MM-BR-161: the PO's currency and rate; else the request's, the saved receipt's or the vendor's currency and the
    // receipt date's rate (BC-BR-412)
    private async Task<(string CurrencyCode, decimal ExchangeRate)> CurrencyAsync(
        SaveGoodsReceiptRequest request, DateOnly asOf, GoodsReceiptRow? stored, int keptCount, GoodsReceiptVendorRow vendor, string baseCurrency,
        IEnumerable<ReceiptPoLine> poLines, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var requestedCurrency = Clean(request.CurrencyCode)?.ToUpperInvariant();
        var requestedRate = request.ExchangeRate;
        if (requestedCurrency is null && requestedRate is null && stored is not null && keptCount > 0)
        {
            (requestedCurrency, requestedRate) = (stored.CurrencyCode, stored.ExchangeRate);
        }
        var (currency, rate) = GoodsReceiptRules.DocumentCurrency(requestedCurrency, requestedRate, poLines);
        if (currency.Length == 0)
        {
            currency = vendor.CurrencyCode ?? baseCurrency;
        }
        if (rate == 0m)
        {
            var latest = currency == baseCurrency ? null : await exchangeRates.FindLatestAsync(currency, asOf, companyContext.CompanyId, transaction, cancellationToken);
            rate = ExchangeRateRules.DefaultRate(currency, baseCurrency, latest) ?? throw new DomainException(GoodsReceiptRules.CurrencyCode, currency, 0m);
        }
        return (currency, rate);
    }

    private async Task<IReadOnlyDictionary<long, ReceiptTaxCode>> TaxCodesAsync(
        IEnumerable<long> taxCodeIds, DateOnly grDt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var codes = await taxes.FindTaxCodesAsync([.. taxCodeIds.Distinct()], companyContext.CompanyId, transaction, cancellationToken);
        var result = new Dictionary<long, ReceiptTaxCode>();
        foreach (var code in codes.Where(c => c.UseYn))
        {
            result[code.Id] = new ReceiptTaxCode(await taxRates.GetRateAsync(code, grDt, transaction, cancellationToken), code.TaxKind);
        }
        return result;
    }

    // MM-BR-102: DENY refuses, WARN asks until the user confirms. The lines this save deletes give their qty back first
    private async Task AskOverReceiptAsync(
        bool? confirmed, IReadOnlyList<GoodsReceiptLine> lines, IReadOnlyDictionary<long, ReceiptPoLine> poLines,
        IReadOnlyList<GoodsReceiptLineRow> deleted, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var givenBack = deleted.Where(l => l.PurchaseOrderLineId is not null)
            .GroupBy(l => l.PurchaseOrderLineId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.GrQty));
        var available = poLines.ToDictionary(
            p => p.Key, p => p.Value with { ReceivedQty = p.Value.ReceivedQty - givenBack.GetValueOrDefault(p.Key) });
        var over = GoodsReceiptRules.OverReceipts(lines, available);
        if (over.Count == 0)
        {
            return;
        }
        var first = over[0];
        var mode = OverReceiptModes.OrDefault(await receipts.FindOverReceiptModeAsync(companyContext.CompanyId, transaction, cancellationToken));
        if (mode == OverReceiptModes.Deny)
        {
            throw new DomainException(GoodsReceiptRules.OverReceiptCode, first.PoNo, first.Seq, first.RemainingQty);
        }
        if (confirmed != true)
        {
            throw new ConfirmationRequiredException(
                GoodsReceiptRules.OverReceiptWarningCode, GoodsReceiptRules.ConfirmOverReceiptField, first.PoNo, first.Seq, first.RemainingQty);
        }
    }

    // An invoiced or returned receipt (MM-BR-104) takes only new Lot attributes of its saved lines (MM-BR-364)
    private async Task UpdateLotAttributesAsync(
        GoodsReceiptRow row, IReadOnlyList<GoodsReceiptLineRow> lines, SaveGoodsReceiptRequest request, string user,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var storedById = lines.ToDictionary(l => l.Id);
        var inputs = request.Lines
            .Select(l => (l.Id, Line: l.Id is { } lineId && storedById.TryGetValue(lineId, out var saved)
                ? Input(l, saved.WarehouseId, saved.TaxCodeId)
                : Input(l, row.WarehouseId, 0)))
            .ToList();
        var header = new GoodsReceiptHeader(
            request.VendorId, request.GrDt, request.WarehouseId ?? row.WarehouseId, Clean(request.RefNo)?.ToUpperInvariant(),
            Clean(request.Remarks), Clean(request.CurrencyCode)?.ToUpperInvariant() ?? row.CurrencyCode, request.ExchangeRate ?? row.ExchangeRate,
            request.TaxIncluded ?? row.TaxIncluded);
        GoodsReceiptRules.EnsureLotAttributesOnly(row.GrNo, Header(row), header, [.. lines.Select(l => l.ToStored())], inputs);

        var lotManaged = await receipts.FindLotManagedItemsAsync([.. lines.Select(l => l.ItemId).Distinct()], companyContext.CompanyId, transaction, cancellationToken);
        var writes = inputs.Select(i => (Saved: storedById[i.Id!.Value], i.Line.Lot))
            .Where(x => x.Saved.LotId is not null)
            .Select(x => new ReceiptLotWrite(
                x.Saved.LotId!.Value,
                LotRules.CheckAttributes(
                    x.Saved.Seq, lotManaged.Contains(x.Saved.ItemId), x.Lot?.SupplierLotNo, x.Lot?.MfgDt, x.Lot?.ExpiryDt),
                null))
            .ToList();
        await receipts.SetLotAttributesAsync(writes, user, companyContext.CompanyId, transaction, cancellationToken);
        if (!await receipts.TouchAsync(row.Id, row.UpdatedAt, user, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
    }

    // MM-BR-911: a deleted line closes its Pallets, which must still be as the receipt made them, before its stock goes back
    // (so the reversal is not held by MM-BR-916) and before the line row goes (the Pallets and Lots point at it)
    private async Task ReleaseDeletedLinesAsync(
        string grNo, PreparedSave save, DateOnly closeDt, IDbTransaction transaction, string user, CancellationToken cancellationToken)
    {
        if (save.Deleted.Count == 0)
        {
            return;
        }
        var lineIds = save.Deleted.Select(l => l.Id).ToList();
        var linePallets = await pallets.LockByReceiptLinesAsync(lineIds, companyContext.CompanyId, transaction, cancellationToken);
        foreach (var pallet in linePallets)
        {
            PalletRules.EnsureAsReceived(pallet.PalletNo, pallet.AsReceived);
        }
        if (linePallets.Count > 0)
        {
            await pallets.CloseForDeletedLinesAsync(
                [.. linePallets.Select(p => p.Id)], closeDt, grNo, user, companyContext.CompanyId, transaction, cancellationToken);
        }
        await receipts.UnlinkLotsAsync(lineIds, companyContext.CompanyId, transaction, cancellationToken);
    }

    // BC-BR-604: only a draft may have no receipt date, and a draft moves no stock and writes no posting event, so every receipt
    // that does has one
    private static DateOnly Dated(DateOnly? grDt) =>
        grDt ?? throw new InvalidOperationException("A goods receipt that is not a draft has a receipt date (BC-BR-604).");

    // MM-BR-601: a delete is reversed on the day it is made, never before the receipt itself
    private DateOnly ReversalDt(GoodsReceiptHeader header)
    {
        var today = clock.Today();
        var grDt = Dated(header.GrDt);
        return today < grDt ? grDt : today;
    }

    // The side effects of a save in the receipt's transaction: stock (MM-BR-111, MM-BR-601), Lots and their attributes
    // (MM-BR-353, MM-BR-364), Pallets (MM-BR-910), PO received qty and status (MM-BR-108, MM-BR-109) and standard purchase
    // prices (MM-BR-110). MM-BR-601: an edit reverses the deleted lines on their own dates, the issues among them before the new
    // lines are posted and the receipts after, so no step reads a balance below both the old and the new receipt; a delete
    // reverses them on the processing date
    private async Task ApplyAsync(
        long id, string grNo, PreparedSave save, bool edit, string user, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var header = save.Write.Header;
        // Service lines have no movement to reverse
        var movementIds = save.Deleted.Count == 0
            ? []
            : await receipts.FindOpenMovementIdsAsync(grNo, [.. save.Deleted.Select(l => l.Seq)], companyContext.CompanyId, transaction, cancellationToken);
        if (edit)
        {
            await inventory.ReverseOnOriginalDatesAsync(movementIds, ReversalSide.Decreases, user, transaction, cancellationToken);
        }
        else if (movementIds.Count > 0)
        {
            await inventory.ReverseAsync(movementIds, ReversalDt(header), user, transaction, cancellationToken);
        }
        var lotWrites = save.Write.Lines.Where(l => l.Id is not null && l.LotId is not null)
            .Select(l => new ReceiptLotWrite(l.LotId!.Value, l.Lot ?? LotAttributes.None, null))
            .ToList();
        if (save.Added.Count > 0)
        {
            // Service items have no stock; the inventory service skips them (MM-BR-008). A lot-managed item gets a new Lot (MM-BR-353)
            var posted = await inventory.PostAsync(
                [.. save.Added.Select(l => new StockMovementRequest(
                    MovementType.GoodsReceipt, Dated(header.GrDt), l.ItemId, l.WarehouseId, l.GrQty, l.StockPrice, grNo, l.Seq,
                    LocationId: l.LocationId))],
                user, transaction, cancellationToken);
            var movements = posted.Where(m => m.LotId is not null && m.RefSeq is not null).ToDictionary(m => m.RefSeq!.Value);
            if (movements.Count > 0)
            {
                await receipts.SetLineKeysAsync(
                    id, movements.ToDictionary(m => m.Key, m => (m.Value.LocationId!.Value, m.Value.LotId!.Value)), companyContext.CompanyId, transaction, cancellationToken);
                var lineIds = (await receipts.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken)).ToDictionary(l => l.Seq, l => l.Id);
                var added = save.Added.Where(l => movements.ContainsKey(l.Seq)).ToList();
                lotWrites.AddRange(added.Select(l => new ReceiptLotWrite(
                    movements[l.Seq].LotId!.Value, l.Lot ?? LotAttributes.None, lineIds[l.Seq])));
                await CreatePalletsAsync(grNo, Dated(header.GrDt), added, movements, lineIds, user, transaction, cancellationToken);
            }
            // MM-BR-110: prices in the base currency only; a foreign price has no standard price to replace (as MM-BR-016)
            if (header.CurrencyCode == save.BaseCurrencyCode)
            {
                await receipts.SetStandardPricesAsync(
                    save.Added.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Last().GrPrc), user, companyContext.CompanyId, transaction, cancellationToken);
            }
        }
        if (edit)
        {
            await inventory.ReverseOnOriginalDatesAsync(movementIds, ReversalSide.Increases, user, transaction, cancellationToken);
        }

        if (lotWrites.Count > 0)
        {
            await receipts.SetLotAttributesAsync(lotWrites, user, companyContext.CompanyId, transaction, cancellationToken);
        }

        var qtyByPoLine = save.Added.Where(l => l.PurchaseOrderLineId is not null).Select(l => (Line: l.PurchaseOrderLineId!.Value, Qty: l.GrQty))
            .Concat(save.Deleted.Where(l => l.PurchaseOrderLineId is not null).Select(l => (Line: l.PurchaseOrderLineId!.Value, Qty: -l.GrQty)))
            .GroupBy(x => x.Line).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        if (qtyByPoLine.Count == 0)
        {
            return;
        }
        await receipts.AddReceiptQtyAsync(qtyByPoLine, user, companyContext.CompanyId, transaction, cancellationToken);
        var orderIds = qtyByPoLine.Keys.Where(save.PoLines.ContainsKey).Select(l => save.PoLines[l].PurchaseOrderId).Distinct().ToList();
        foreach (var order in (await receipts.FindPoQuantitiesAsync(orderIds, companyContext.CompanyId, transaction, cancellationToken)).GroupBy(q => q.PurchaseOrderId))
        {
            if (!PoStatusCode.TryParse(order.First().Status, out var status))
            {
                continue;
            }
            var after = PoStatusRules.AfterReceipt(status, [.. order.Select(q => (q.PoQty, q.ReceivedQty))]);
            if (after != status)
            {
                await receipts.SetPoStatusAsync(order.Key, after, user, companyContext.CompanyId, transaction, cancellationToken);
            }
        }
    }

    // MM-BR-910: a stock line with a Pallet qty is split into Pallets of that qty on its Location and new Lot, numbered PL + yymm
    // of the receipt date
    private async Task CreatePalletsAsync(
        string grNo, DateOnly grDt, IReadOnlyList<GoodsReceiptLine> added, Dictionary<int, GoodsMovement> movements,
        Dictionary<int, long> lineIds, string user, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var parts = added.Where(l => l.PalletQty is not null)
            .SelectMany(l => PalletRules.Split(l.GrQty, l.PalletQty!.Value).Select(qty => (Line: l, Qty: qty)))
            .ToList();
        if (parts.Count == 0)
        {
            return;
        }
        var palletNos = await numbers.NextAsync(DocumentNumberFormat.Pallet, [.. parts.Select(_ => grDt)], user, transaction, cancellationToken);
        await pallets.InsertAsync(
            [.. parts.Zip(palletNos, (p, no) => new NewPallet(
                no, p.Line.ItemId, movements[p.Line.Seq].LotId!.Value, p.Line.WarehouseId, movements[p.Line.Seq].LocationId!.Value, p.Qty,
                lineIds[p.Line.Seq], grDt, grNo, p.Line.Seq))],
            user, companyContext.CompanyId, transaction, cancellationToken);
    }

    private async Task<GoodsReceiptDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var r = await receipts.FindAsync(id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await receipts.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var palletNos = await pallets.FindNumbersByReceiptAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var status = GoodsReceiptRules.StatusOf(r.TotGrAmt, [.. lines.Select(l => (l.GrQty, l.InvoicedQty, l.ReturnedQty))]);
        var canUnconfirm = await confirmations.CanUnconfirmAsync(
            ConfirmableDocument.GoodsReceipt, r.Id, r.ConfirmStatus, r.GrDt ?? clock.Today(), companyContext.CompanyId, transaction, cancellationToken);
        return new GoodsReceiptDto(
            r.Id, r.GrNo, status, r.VendorId, r.VendorName, r.GrDt, r.WarehouseId, r.RefNo, r.Remarks, r.CurrencyCode, r.ExchangeRate,
            r.SupplyAmt, r.TaxAmt, r.TotGrAmt, r.TotBaseAmt,
            [.. lines.Select(l => new GoodsReceiptLineDto(
                l.Id, l.Seq, l.ItemId, l.ItemCd, l.ItemName, l.Unit, l.WarehouseId, l.WarehouseCode, l.LotId, l.LotNo, l.GrQty, l.GrPrc,
                l.GrAmt, l.TaxCodeId, l.TaxCode, l.SupplyAmt, l.TaxAmt, l.Deductible, l.PurchaseOrderLineId, l.PoNo, l.PoSeq, l.PoQty,
                l.PoReceivedQty, l.InvoicedQty, l.ReturnedQty, l.LocationId, l.LocationCode, l.SupplierLotNo, l.MfgDt, l.ExpiryDt,
                l.PalletQty, palletNos.GetValueOrDefault(l.Id) ?? []))],
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy, r.TaxIncluded, r.ConfirmStatus, canUnconfirm);
    }

    private static GoodsReceiptHeader Header(GoodsReceiptRow row) =>
        new(row.VendorId, row.GrDt, row.WarehouseId, row.RefNo, row.Remarks, row.CurrencyCode, row.ExchangeRate, row.TaxIncluded);

    private static GoodsReceiptLineInput Input(SaveGoodsReceiptLineRequest line, long defaultWarehouseId, long defaultTaxCodeId) => new(
        line.ItemId, Clean(line.ItemName), line.WarehouseId ?? defaultWarehouseId, line.GrQty, line.GrPrc, line.TaxCodeId ?? defaultTaxCodeId,
        line.Deductible, line.PurchaseOrderLineId, line.LocationId, line.PalletQty,
        new LotAttributes(line.SupplierLotNo, line.MfgDt, line.ExpiryDt));

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>A checked save: what to write, the new and deleted lines, the locked PO lines and the base currency.</summary>
    private sealed record PreparedSave(
        GoodsReceiptWrite Write, IReadOnlyList<GoodsReceiptLine> Added, IReadOnlyList<GoodsReceiptLineRow> Deleted,
        IReadOnlyDictionary<long, ReceiptPoLine> PoLines, string BaseCurrencyCode);
}
