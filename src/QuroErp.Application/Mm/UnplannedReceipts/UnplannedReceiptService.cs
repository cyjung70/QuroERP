using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.UnplannedReceipts;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Codes;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.UnplannedReceipts;
using QuroErp.Domain.Mm.Warehouses;

namespace QuroErp.Application.Mm.UnplannedReceipts;

/// <summary>
/// Unplanned receipts (MM-UC-005, MM-BR-201~211): stock that comes in without a purchase order. One save is one transaction: header,
/// lines, number (MM-BR-208) and the receipt movements of the lines (MM-BR-204). A saved line is never changed: a change deletes it and
/// adds a new one, and a deleted line, or every line of a deleted receipt, takes its receipt back with a reversal of the opposite sign
/// (MM-BR-206, MM-BR-207, MM-BR-601). Every write locks the header row and checks updatedAt (409).
/// </summary>
public sealed class UnplannedReceiptService(
    IUnplannedReceiptRepository receipts,
    IInventoryRepository stock,
    IWarehouseRepository warehouseMasters,
    ILocalizationRepository localization,
    ICodeValidator codes,
    InventoryService inventory,
    DocumentNumberService numbers,
    IBusinessClock clock,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IPostingEventPublisher posting)
{
    public const string RequiredCode = "Common-E-005";
    public const string InvalidCode = "Common-E-002";
    public const string NotFoundCode = "Common-E-006";

    /// <summary>Receipts, newest first, at most <see cref="UnplannedReceiptRoutes.MaxListSize"/> rows.</summary>
    public async Task<IReadOnlyList<UnplannedReceiptSummaryDto>> SearchAsync(
        UnplannedReceiptSearchQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var filter = new UnplannedReceiptFilter(
            query.From, query.To, Upper(query.UrNo), query.WarehouseId, Trim(query.Dept), UnplannedReceiptRoutes.MaxListSize);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await receipts.SearchAsync(filter, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => r.ToSummary())];
    }

    /// <exception cref="NotFoundException">404 Common-E-006.</exception>
    public async Task<UnplannedReceiptDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Saves a new receipt with the next UR number of its month (MM-BR-208) and receives every line into its warehouse, Location and
    /// Lot at the line amount (MM-BR-203, MM-BR-204). A Kit line receives its components (MM-BR-007).
    /// </summary>
    /// <exception cref="DomainException">
    /// 422 Common-E-005 / Common-E-002 for a missing or wrong value, MM-E-201, MM-E-202, MM-E-203, MM-E-710 the consignment warehouse,
    /// BC-E-423 too many decimals, MM-E-002 a closed month, and the key checks of <see cref="InventoryService.PostAsync"/> (MM-E-713,
    /// MM-E-363, MM-E-352, MM-E-356).
    /// </exception>
    public async Task<UnplannedReceiptDto> CreateAsync(SaveUnplannedReceiptRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (dept, requestor) = await HeaderFieldsAsync(request, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var save = await PrepareAsync(request, dept, requestor, stored: null, storedLines: [], user, tx, cancellationToken);
        var urNo = await numbers.NextAsync(DocumentNumberFormat.UnplannedReceipt, save.Header.UrDt, user, tx, cancellationToken);
        var id = await receipts.InsertAsync(urNo, save.Header, user, companyContext.CompanyId, tx, cancellationToken);
        await PostAsync(id, urNo, save.Header, save.Added, user, tx, cancellationToken);
        var dto = await ReadAsync(id, tx, cancellationToken);
        await posting.PublishAllAsync(
            [Event(PostingEventTypes.GoodsReceiptPosted, id, urNo, save.Header.UrDt, inventory.TakeWritten(tx).Posted)],
            user, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Changes the department, requester, remarks and header warehouse, adds lines and deletes the saved lines left out. A deleted line
    /// takes its receipt back on the receipt date (MM-BR-204, MM-BR-601); the date stays while lines are saved (MM-BR-205).
    /// </summary>
    /// <exception cref="DomainException">
    /// MM-E-205, MM-E-206, MM-E-002 when the receipt's month is closed, the stock checks of the reversal (MM-E-001, 009, 010, 356, 714)
    /// and the checks of <see cref="CreateAsync"/>.
    /// </exception>
    /// <exception cref="ConcurrencyException">409 when updatedAt is missing or differs, or a line id is not one of this receipt.</exception>
    /// <exception cref="NotFoundException">404 Common-E-006.</exception>
    public async Task<UnplannedReceiptDto> UpdateAsync(
        long id, SaveUnplannedReceiptRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (dept, requestor) = await HeaderFieldsAsync(request, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var row = await LockAsync(id, request.UpdatedAt ?? default, tx, cancellationToken);
        var storedLines = await receipts.FindLinesAsync(id, companyContext.CompanyId, tx, cancellationToken);
        var save = await PrepareAsync(request, dept, requestor, row, storedLines, user, tx, cancellationToken);

        // MM-BR-601, an edit: the deleted lines are reversed on their own date. Issues first, then the new lines, then the receipts, so
        // no step reads a balance below both the old and the new content
        var movementIds = save.Deleted.Count == 0
            ? []
            : await receipts.FindOpenMovementIdsAsync(row.UrNo, [.. save.Deleted.Select(l => l.Seq)], companyContext.CompanyId, tx, cancellationToken);
        await inventory.ReverseOnOriginalDatesAsync(movementIds, ReversalSide.Decreases, user, tx, cancellationToken);
        if (!await receipts.UpdateAsync(
                id, save.Header, [.. save.Deleted.Select(l => l.Id)], row.UpdatedAt, user, companyContext.CompanyId, tx, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await PostAsync(id, row.UrNo, save.Header, save.Added, user, tx, cancellationToken);
        await inventory.ReverseOnOriginalDatesAsync(movementIds, ReversalSide.Increases, user, tx, cancellationToken);
        var dto = await ReadAsync(id, tx, cancellationToken);

        // posting-events.md: the deleted lines reversed, then the new lines posted
        var moved = inventory.TakeWritten(tx);
        await posting.PublishAllAsync(
            [
                Event(PostingEventTypes.GoodsReceiptReversed, id, row.UrNo, PostingEvents.ReversalDt(moved.Reversals, row.UrDt), moved.Reversals),
                Event(PostingEventTypes.GoodsReceiptPosted, id, row.UrNo, save.Header.UrDt, moved.Posted),
            ], user, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// MM-BR-207: takes back the receipt of every line on the processing date (today, or the receipt date when later; MM-BR-601), then
    /// deletes the receipt.
    /// </summary>
    /// <exception cref="DomainException">MM-E-002 for a closed month and the stock checks of the reversal (MM-E-001, 009, 010, 356, 714).</exception>
    /// <exception cref="ConcurrencyException">409 when updatedAt is no longer the stored one.</exception>
    /// <exception cref="NotFoundException">404 Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var row = await LockAsync(id, updatedAt, tx, cancellationToken);
        InventoryClosing.EnsureOpen(await stock.GetCloseYearMonthAsync(companyContext.CompanyId, tx, cancellationToken), row.UrDt);
        var reversalDt = PostingEvents.ReversalDt(clock.Today(), row.UrDt);
        var movementIds = await receipts.FindOpenMovementIdsAsync(row.UrNo, null, companyContext.CompanyId, tx, cancellationToken);
        await inventory.ReverseAsync(movementIds, reversalDt, user, tx, cancellationToken);
        if (!await receipts.DeleteAsync(id, row.UpdatedAt, companyContext.CompanyId, tx, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await posting.PublishAllAsync(
            [Event(PostingEventTypes.GoodsReceiptReversed, id, row.UrNo, reversalDt, inventory.TakeWritten(tx).Reversals)],
            user, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// MM-BR-209~211: reads a line file. All rows become lines with the file qty and amount and the header warehouse, or none when any
    /// row is wrong. Nothing is saved.
    /// </summary>
    /// <exception cref="DomainException">MM-E-209 for a file over 1 MB or 1,000 lines.</exception>
    public async Task<UnplannedReceiptLineFileResult> ReadLineFileAsync(
        UnplannedReceiptLineFileQuery query, string text, long byteLength, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (rows, errors) = UnplannedReceiptLineFile.Parse(text, byteLength);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var items = (await receipts.FindItemsByCodeAsync(
                [.. rows.Select(r => r.ItemCd).Distinct()], companyContext.CompanyId, uow.Transaction, cancellationToken))
            .ToDictionary(i => i.ItemCd, StringComparer.Ordinal);
        await uow.CommitAsync(cancellationToken);

        var lines = new List<UnplannedReceiptFileLineDto>(rows.Count);
        var all = errors.ToList();
        foreach (var row in rows)
        {
            var reason = !items.TryGetValue(row.ItemCd, out var item) ? UnplannedReceiptLineFile.NotFoundReason
                : !item.ToItem().InUse ? UnplannedReceiptLineFile.NotInUseReason
                : item.Type == ItemStock.Service ? UnplannedReceiptLineFile.NotStockReason
                : null;
            if (reason is not null)
            {
                all.Add(new UnplannedReceiptFileError(row.LineNo, row.ItemCd, reason));
                continue;
            }
            lines.Add(new UnplannedReceiptFileLineDto(
                row.LineNo, item!.Id, item.ItemCd, item.ItemName, item.Unit, row.UrQty, row.UrAmt, query.WarehouseId));
        }
        // MM-BR-210: one wrong row and nothing is added
        return all.Count > 0
            ? new UnplannedReceiptLineFileResult(
                [], [.. all.OrderBy(e => e.LineNo).Select(e => new UnplannedReceiptLineFileErrorDto(e.LineNo, e.Value, e.Reason))])
            : new UnplannedReceiptLineFileResult(lines, []);
    }

    // posting-events.md: an unplanned receipt brings stock in like a goods receipt; its movements are its amounts. A save that moved
    // nothing (a header change) writes no event
    private static PostingEvent? Event(string eventType, long id, string urNo, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements) =>
        movements.Count == 0
            ? null
            : new(eventType, DocumentNumberFormat.UnplannedReceipt.Prefix, id, urNo, eventDt, PostingPayload.OfMovements(movements));

    private async Task<UnplannedReceiptRow> LockAsync(
        long id, DateTimeOffset updatedAt, IDbTransaction tx, CancellationToken cancellationToken)
    {
        var row = await receipts.FindAsync(id, forUpdate: true, companyContext.CompanyId, tx, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        return row.UpdatedAt == updatedAt ? row : throw new ConcurrencyException();
    }

    // Department (a DEPARTMENT code in use) and requester are required; the requester is kept in upper case. Codes are checked before
    // the save transaction (codes.md)
    private async Task<(string Dept, string Requestor)> HeaderFieldsAsync(
        SaveUnplannedReceiptRequest request, CancellationToken cancellationToken)
    {
        var dept = Trim(request.Dept) ?? throw new DomainException(RequiredCode, "dept");
        var requestor = Upper(request.Requestor) ?? throw new DomainException(RequiredCode, "requestor");
        await codes.EnsureValidAsync(CodeMajors.Department, dept, cancellationToken);
        return (dept, requestor);
    }

    // Everything a save checks before it writes: the closing (MM-BR-004), the date (MM-BR-205), the saved lines (MM-BR-206), the
    // warehouses (MM-BR-703, MM-BR-710) and each new line's qty, item and amount (MM-BR-201~203)
    private async Task<PreparedSave> PrepareAsync(
        SaveUnplannedReceiptRequest request, string dept, string requestor, UnplannedReceiptRow? stored,
        IReadOnlyList<UnplannedReceiptLineDto> storedLines, string user, IDbTransaction tx, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var warehouseId = request.WarehouseId ?? stored?.WarehouseId
            ?? await receipts.FindDefaultWarehouseAsync(user, companyId, tx, cancellationToken)
            ?? throw new DomainException(RequiredCode, "warehouseId");
        var header = new UnplannedReceiptHeader(
            request.UrDt ?? stored?.UrDt ?? clock.Today(), dept, requestor, Trim(request.Remarks), warehouseId);
        var closeYearMonth = await stock.GetCloseYearMonthAsync(companyId, tx, cancellationToken);
        if (stored is not null)
        {
            InventoryClosing.EnsureOpen(closeYearMonth, stored.UrDt);
            UnplannedReceiptRules.EnsureDateChange(stored.UrNo, stored.UrDt, storedLines.Count, header.UrDt);
        }
        InventoryClosing.EnsureOpen(closeYearMonth, header.UrDt);

        // MM-BR-206: saved lines come back unchanged with their id; the ones left out are deleted
        var requested = request.Lines ?? [];
        var storedById = storedLines.ToDictionary(l => l.Id);
        var keptIds = new HashSet<long>();
        foreach (var line in requested.Where(l => l.Id is not null))
        {
            // A line id of another receipt, or one line twice, means the screen is stale
            var saved = storedById.GetValueOrDefault(line.Id!.Value) ?? throw new ConcurrencyException();
            if (!keptIds.Add(saved.Id))
            {
                throw new ConcurrencyException();
            }
            UnplannedReceiptRules.EnsureUnchanged(
                new StoredUnplannedReceiptLine(
                    saved.Id, saved.Seq, saved.ItemId, saved.UrQty, saved.UrAmt, saved.WarehouseId, saved.LocationId, saved.LotId, saved.LotNo),
                Input(line));
        }
        var deleted = storedLines.Where(l => !keptIds.Contains(l.Id)).ToList();
        var addedRequests = requested.Where(l => l.Id is null).ToList();

        var items = (await receipts.FindItemsAsync([.. addedRequests.Select(l => l.ItemId).OfType<long>().Distinct()], companyId, tx, cancellationToken))
            .ToDictionary(i => i.Id);
        var (policy, amountDecimals) = await DecimalsAsync(tx, cancellationToken);
        var nextSeq = storedLines.Count == 0 ? 1 : storedLines.Max(l => l.Seq) + 1;
        var added = new List<PreparedLine>(addedRequests.Count);
        for (var i = 0; i < addedRequests.Count; i++)
        {
            var seq = nextSeq + i;
            var line = addedRequests[i];
            var item = line.ItemId is { } itemId ? items.GetValueOrDefault(itemId)?.ToItem() : null;
            UnplannedReceiptRules.EnsureLine(seq, Input(line), item);
            var qty = line.UrQty!.Value;
            var amount = line.UrAmt!.Value;
            policy.EnsureQty(DecimalModule.Mm, qty, $"lines[{i}].urQty");
            if (Rounding.DecimalPlaces(amount) > amountDecimals)
            {
                throw new DomainException(DecimalPolicy.TooManyDecimalsCode, $"lines[{i}].urAmt", amountDecimals);
            }
            // MM-BR-007: a Kit is received as its components, on Location and Lot '*'
            var kit = item!.IsKit;
            added.Add(new PreparedLine(
                seq, item.ItemId, qty, amount, line.WarehouseId ?? header.WarehouseId, kit ? null : line.LocationId, kit ? null : line.LotId,
                kit ? null : Trim(line.LotNo)));
        }

        // MM-BR-703: the line warehouse, the header's by default; only warehouses in use, and never the consignment one (MM-BR-710).
        // A saved header warehouse that went out of use may stay
        var warehouseIds = added.Select(l => l.WarehouseId)
            .Concat(header.WarehouseId == stored?.WarehouseId ? [] : [header.WarehouseId]).Distinct().ToList();
        var warehouses = (await receipts.FindWarehousesAsync(warehouseIds, companyId, tx, cancellationToken)).ToDictionary(w => w.Id);
        foreach (var id in warehouseIds.Where(id => warehouses.GetValueOrDefault(id) is not { InUse: true }))
        {
            throw new DomainException(InvalidCode, "warehouseId", id);
        }
        WarehouseRules.EnsureUserSelectable(
            warehouseIds.Select(id => (long?)id), await warehouseMasters.FindConsignmentAsync(companyId, tx, cancellationToken));
        return new PreparedSave(header, added, deleted);
    }

    // MM-BR-204: each line is received at amount / qty for its amount (MM-BR-203), on the Location and Lot it names ('*' when none,
    // MM-BR-713, MM-BR-365). The line keeps the Location and Lot its movement took
    private async Task PostAsync(
        long id, string urNo, UnplannedReceiptHeader header, IReadOnlyList<PreparedLine> lines, string user, IDbTransaction tx,
        CancellationToken cancellationToken)
    {
        if (lines.Count == 0)
        {
            return;
        }
        var posted = await inventory.PostAsync(
            [.. lines.Select(l => new StockMovementRequest(
                MovementType.UnplannedReceipt, header.UrDt, l.ItemId, l.WarehouseId, l.UrQty, UnplannedReceiptRules.StockPrice(l.UrQty, l.UrAmt),
                urNo, l.Seq, l.LotId, l.LotNo, l.UrAmt, l.LocationId))],
            user, tx, cancellationToken);
        // A Kit line's movements are its components', so the line keeps the '*' keys
        var keys = posted.Where(m => m.SetItemId is null && m.RefSeq is not null)
            .GroupBy(m => m.RefSeq!.Value).ToDictionary(g => g.Key, g => g.First());
        await receipts.InsertLinesAsync(
            id,
            [.. lines.Select(l => keys.TryGetValue(l.Seq, out var m)
                ? new NewUnplannedReceiptLine(l.Seq, l.ItemId, l.UrQty, l.UrAmt, l.WarehouseId, m.LocationId, m.LotId)
                : new NewUnplannedReceiptLine(l.Seq, l.ItemId, l.UrQty, l.UrAmt, l.WarehouseId, null, null))],
            user, companyContext.CompanyId, tx, cancellationToken);
    }

    private async Task<UnplannedReceiptDto> ReadAsync(long id, IDbTransaction tx, CancellationToken cancellationToken)
    {
        var row = await receipts.FindAsync(id, forUpdate: false, companyContext.CompanyId, tx, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await receipts.FindLinesAsync(id, companyContext.CompanyId, tx, cancellationToken);
        return new UnplannedReceiptDto(
            row.Id, row.UrNo, row.UrDt, row.Dept, row.Requestor, row.Remarks, row.WarehouseId, row.WarehouseCode, row.TotAmt, lines,
            row.UpdatedAt, row.CreatedAt, row.CreatedBy, row.UpdatedBy);
    }

    // BC-BR-421, BC-BR-423: the MM qty decimals and the base currency's amount decimals
    private async Task<(DecimalPolicy Policy, int AmountDecimals)> DecimalsAsync(IDbTransaction tx, CancellationToken cancellationToken)
    {
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, tx, cancellationToken);
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var policy = new DecimalPolicy(
            company?.CountryCode ?? CountryProfiles.Us,
            (await localization.FindDecimalSettingsAsync(companyContext.CompanyId, tx, cancellationToken))
                .Select(d => new DecimalSetting(d.Module, d.QtyDecimals, Rounding.ParseMode(d.RoundingMode))),
            (await localization.FindCountryDecimalsAsync(tx, cancellationToken))
                .Select(d => new CountryDecimal(d.CountryCode, d.Module, d.UnitPriceDecimals)),
            currencies.ToDictionary(c => c.CurrencyCode, c => c.CountryCode));
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        return (policy, rounder.DecimalsOf(baseCurrency));
    }

    private static UnplannedReceiptLineInput Input(SaveUnplannedReceiptLineRequest line) =>
        new(line.ItemId, line.UrQty, line.UrAmt, line.WarehouseId, line.LocationId, line.LotId, line.LotNo);

    private static string? Trim(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? Upper(string? text) => Trim(text)?.ToUpperInvariant();

    private sealed record PreparedLine(
        int Seq, long ItemId, decimal UrQty, decimal UrAmt, long WarehouseId, long? LocationId, long? LotId, string? LotNo);

    private sealed record PreparedSave(
        UnplannedReceiptHeader Header, IReadOnlyList<PreparedLine> Added, IReadOnlyList<UnplannedReceiptLineDto> Deleted);
}
