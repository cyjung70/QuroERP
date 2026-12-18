using System.Data;
using System.Globalization;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.StockCounts;
using QuroErp.Domain.Bc.Items;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Codes;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.Lots;
using QuroErp.Domain.Mm.Warehouses;

namespace QuroErp.Application.Mm.StockCounts;

/// <summary>
/// Stock counts (MM-UC-006, MM-BR-301~308, MM-BR-358). A count is taken in one warehouse (MM-BR-703) per item + Location + Lot.
/// Saving it reads the book qty and amount at the count date (MM-BR-302) and posts each difference as a CT movement on that date,
/// in the document's transaction (MM-BR-303, MM-BR-304). A saved count keeps its lines; deleting it reverses every difference
/// movement (MM-BR-307).
/// </summary>
public sealed class StockCountService(
    IStockCountRepository counts,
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

    /// <summary>Counts, newest first, at most <see cref="StockCountRoutes.MaxListSize"/> rows.</summary>
    public async Task<IReadOnlyList<StockCountSummaryDto>> SearchAsync(StockCountSearchQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var filter = new StockCountFilter(query.From, query.To, Upper(query.CtNo), query.WarehouseId, StockCountRoutes.MaxListSize);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await counts.SearchAsync(filter, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => r.ToSummary())];
    }

    /// <summary>
    /// MM-BR-301, MM-BR-302: the count sheet of the warehouse at the count date: every countable item of the conditions with the
    /// book qty of each of its Location and Lot keys there, or one '*' row at 0. The count qty starts as the book qty.
    /// </summary>
    /// <exception cref="DomainException">
    /// 422 Common-E-005 without a warehouse, Common-E-002 for a warehouse not in use or an unknown code value, MM-E-710 the
    /// consignment warehouse.
    /// </exception>
    public async Task<StockCountSheetDto> GetSheetAsync(StockCountSheetQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var warehouseId = query.WarehouseId ?? throw new DomainException(RequiredCode, "warehouseId");
        var itemClass = Trim(query.ItemClass);
        var validFlag = Upper(query.ValidFlag) ?? Item.ValidFlagYes;
        await codes.EnsureValidAsync(CodeMajors.ItemClass, itemClass, cancellationToken);
        await codes.EnsureValidAsync(CodeMajors.DisplayOptions, validFlag, cancellationToken);
        var ctDt = query.CtDt ?? clock.Today();

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var warehouse = await WarehouseAsync(warehouseId, tx, cancellationToken);
        var lines = await counts.FindSheetAsync(
            new StockCountSheetFilter(warehouseId, ctDt, itemClass, query.ItemId, validFlag == StockCountRoutes.AllValidFlags ? null : validFlag),
            companyContext.CompanyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new StockCountSheetDto(warehouse.Id, warehouse.WarehouseCode, ctDt, lines);
    }

    /// <exception cref="NotFoundException">404 Common-E-006.</exception>
    public async Task<StockCountDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// MM-BR-302~308, MM-BR-358: numbers the count (CT + yymm of the count date), reads each line's book qty and amount at the
    /// count date, saves the lines and posts each difference as a CT movement on the count date at the moving average cost.
    /// </summary>
    /// <exception cref="DomainException">
    /// 422 Common-E-005 / Common-E-002 for a missing or wrong value, MM-E-305, MM-E-306, MM-E-358, MM-E-710 the consignment
    /// warehouse, MM-E-713 a Location the line cannot use, MM-E-363 a Lot other than '*' for an item without lot management,
    /// MM-E-355 a Lot the item does not have, MM-E-002 a closed month, and the stock errors of <see cref="InventoryService.PostAsync"/>
    /// (MM-E-001, 009, 010, 356, 714, 916).
    /// </exception>
    public async Task<StockCountDto> CreateAsync(SaveStockCountRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var save = await PrepareAsync(request, tx, cancellationToken);
        var ctNo = await numbers.NextAsync(DocumentNumberFormat.StockCount, save.Header.CtDt, user, tx, cancellationToken);
        var id = await counts.InsertAsync(ctNo, save.Header, user, companyContext.CompanyId, tx, cancellationToken);
        await counts.InsertLinesAsync(id, save.Lines, user, companyContext.CompanyId, tx, cancellationToken);
        // MM-BR-303, MM-BR-304: a difference above zero receives, below zero issues; a line without one moves nothing
        await inventory.PostAsync(
            [.. save.Lines.Where(l => l.DifQty != 0).Select(l => new StockMovementRequest(
                MovementType.StockCount, save.Header.CtDt, l.ItemId, save.Header.WarehouseId, l.DifQty, l.Prc, ctNo, l.Seq, l.LotId,
                Amount: l.DifAmt, LocationId: l.LocationId))],
            user, tx, cancellationToken);
        var dto = await ReadAsync(id, tx, cancellationToken);
        await PublishAsync(id, ctNo, save.Header.CtDt, inventory.TakeWritten(tx).Posted, user, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// MM-BR-307: a saved count changes its remarks only. The request may leave the date, warehouse and lines out, or send them as
    /// saved; any other value is refused.
    /// </summary>
    /// <exception cref="DomainException">MM-E-307 for a change of the lines, date or warehouse.</exception>
    /// <exception cref="ConcurrencyException">409 when updatedAt is missing or no longer the stored one.</exception>
    /// <exception cref="NotFoundException">404 Common-E-006.</exception>
    public async Task<StockCountDto> UpdateAsync(long id, SaveStockCountRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var row = await LockAsync(id, request.UpdatedAt ?? default, tx, cancellationToken);
        var lines = await counts.FindLinesAsync(id, companyContext.CompanyId, tx, cancellationToken);
        StockCountRules.EnsureUnchanged(
            (request.CtDt is null || request.CtDt == row.CtDt)
            && (request.WarehouseId is null || request.WarehouseId == row.WarehouseId)
            && (request.Lines is null || SameLines(request.Lines, lines)),
            row.CtNo);
        if (!await counts.UpdateRemarksAsync(id, Trim(request.Remarks), row.UpdatedAt, user, companyContext.CompanyId, tx, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var dto = await ReadAsync(id, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// MM-BR-307, MM-BR-601: reverses every difference movement of the count on the processing date (today, or the count date when
    /// later) and deletes it.
    /// </summary>
    /// <exception cref="DomainException">MM-E-002 when the processing date's month is closed, and the stock errors of the reversal.</exception>
    /// <exception cref="ConcurrencyException">409 when updatedAt is no longer the stored one.</exception>
    /// <exception cref="NotFoundException">404 Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var row = await LockAsync(id, updatedAt, tx, cancellationToken);
        var today = clock.Today();
        var reversalDt = today < row.CtDt ? row.CtDt : today;
        var movementIds = await counts.FindOpenMovementIdsAsync(row.CtNo, companyContext.CompanyId, tx, cancellationToken);
        await inventory.ReverseAsync(movementIds, reversalDt, user, tx, cancellationToken);
        if (!await counts.DeleteAsync(id, row.UpdatedAt, companyContext.CompanyId, tx, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        // posting-events.md has one event type for counts: the reversal carries the opposite movements
        await PublishAsync(id, row.CtNo, reversalDt, inventory.TakeWritten(tx).Reversals, user, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    // posting-events.md: a count adjusts stock at cost in the base currency; its movements are its amounts. A count without a
    // difference moved nothing, so it has no event
    private Task PublishAsync(
        long id, string ctNo, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements, string user, IDbTransaction tx,
        CancellationToken cancellationToken) =>
        movements.Count == 0
            ? Task.CompletedTask
            : posting.PublishAllAsync(
                [new PostingEvent(
                    PostingEventTypes.InventoryAdjusted, DocumentNumberFormat.StockCount.Prefix, id, ctNo, eventDt,
                    PostingPayload.OfMovements(movements, new PostingSource(DocumentNumberFormat.StockCount.Prefix, id, ctNo)))],
                user, tx, cancellationToken);

    private async Task<StockCountRow> LockAsync(long id, DateTimeOffset updatedAt, IDbTransaction tx, CancellationToken cancellationToken)
    {
        var row = await counts.FindAsync(id, forUpdate: true, companyContext.CompanyId, tx, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        return row.UpdatedAt == updatedAt ? row : throw new ConcurrencyException();
    }

    // MM-BR-307: the request's lines are the saved ones, in seq order. A Location left out is '*', a Lot left out is '*'
    private static bool SameLines(IReadOnlyList<SaveStockCountLineRequest> requested, IReadOnlyList<StockCountLineDto> saved) =>
        requested.Count == saved.Count
        && requested.Zip(saved).All(p =>
            p.First.ItemId == p.Second.ItemId
            && p.First.NewQty == p.Second.NewQty
            && (p.First.LocationId is { } locationId ? locationId == p.Second.LocationId : p.Second.LocationCode == StockKeyRules.System)
            && (p.First.LotId is { } lotId
                ? lotId == p.Second.LotId
                : string.Equals(Upper(p.First.LotNo) ?? StockKeyRules.System, p.Second.LotNo, StringComparison.Ordinal)));

    // Everything a save checks before it writes: the header and warehouse (MM-BR-703, MM-BR-710), each line's item and qty
    // (MM-BR-305, MM-BR-306), Location (MM-BR-713) and Lot (MM-BR-363, MM-BR-355), one line per key (MM-BR-358); then the book qty
    // and amount at the count date (MM-BR-302) and the difference at the moving average cost (MM-BR-303)
    private async Task<PreparedSave> PrepareAsync(SaveStockCountRequest request, IDbTransaction tx, CancellationToken cancellationToken)
    {
        var warehouseId = request.WarehouseId ?? throw new DomainException(RequiredCode, "warehouseId");
        var requested = request.Lines ?? [];
        if (requested.Count == 0)
        {
            throw new DomainException(RequiredCode, "lines");
        }
        var header = new StockCountHeader(request.CtDt ?? clock.Today(), warehouseId, Trim(request.Remarks));
        InventoryClosing.EnsureOpen(await stock.GetCloseYearMonthAsync(companyContext.CompanyId, tx, cancellationToken), header.CtDt);
        var warehouse = await WarehouseAsync(warehouseId, tx, cancellationToken);

        var itemIds = requested.Select((l, i) => l.ItemId ?? throw new DomainException(RequiredCode, $"lines[{i}].itemId")).ToList();
        // inventory.md step 0: every item row in one pass in id order. Stock of these items cannot move until the count commits,
        // so the book read below is the one the differences are posted against
        var items = (await stock.LockItemsAsync([.. itemIds.Distinct()], companyContext.CompanyId, tx, cancellationToken)).ToDictionary(i => i.ItemId);
        var (policy, amountDecimals) = await DecimalsAsync(tx, cancellationToken);

        var keyed = new List<(int Seq, ItemStock Item, decimal NewQty, long LocationId, long LotId, bool LotGiven)>();
        for (var i = 0; i < requested.Count; i++)
        {
            var seq = i + 1;
            var line = requested[i];
            var item = items.GetValueOrDefault(itemIds[i]);
            var newQty = line.NewQty ?? throw new DomainException(RequiredCode, $"lines[{i}].newQty");
            StockCountRules.EnsureLine(seq, itemIds[i], item?.ItemCd, item?.Type, newQty);
            policy.EnsureQty(DecimalModule.Mm, newQty, $"lines[{i}].newQty");
            var location = await stock.FindLocationAsync(warehouseId, line.LocationId, companyContext.CompanyId, tx, cancellationToken);
            StockKeyRules.EnsureLocation(
                item!.ItemCd, item.LocationManaged, warehouseId, warehouse.WarehouseCode, location,
                line.LocationId?.ToString(CultureInfo.InvariantCulture) ?? StockKeyRules.System);
            var lot = await LotAsync(seq, item, line, tx, cancellationToken);
            keyed.Add((seq, item, newQty, location!.Id, lot.Id, line.LotId is not null || Upper(line.LotNo) is not null));
        }
        StockCountRules.EnsureKeysOnce(keyed.Select(k => (k.Seq, k.Item.ItemCd, k.Item.ItemId, k.LocationId, k.LotId)));

        var book = (await counts.FindBookAsync(
                warehouseId, header.CtDt, [.. keyed.Select(k => (k.Item.ItemId, k.LocationId, k.LotId))], companyContext.CompanyId, tx,
                cancellationToken))
            .ToDictionary(b => (b.ItemId, b.LocationId, b.LotId));
        var lines = keyed.Select(k =>
        {
            var held = book.GetValueOrDefault((k.Item.ItemId, k.LocationId, k.LotId));
            var amounts = StockCountRules.Amounts(held?.Qty ?? 0m, held?.Amt ?? 0m, k.NewQty, k.Item.MovingAverageCost, amountDecimals);
            // MM-BR-355: a count decrease of a lot-managed item names its Lot ('*' chosen counts); an increase without one is '*'
            LotRules.EnsureDecreaseLot(k.Seq, k.Item.LotManaged, amounts.DifQty, k.LotGiven);
            return new NewStockCountLine(
                k.Seq, k.Item.ItemId, k.LocationId, k.LotId, amounts.OldQty, amounts.OldAmt, amounts.NewQty, amounts.NewAmt, amounts.DifQty,
                amounts.DifAmt, amounts.Prc);
        }).ToList();
        return new PreparedSave(header, lines);
    }

    // MM-BR-363, MM-BR-355, MM-BR-358: a line names one Lot of the item, or '*'. Stock found with no Lot on record is counted under '*'
    private async Task<LotRef> LotAsync(int seq, ItemStock item, SaveStockCountLineRequest line, IDbTransaction tx, CancellationToken cancellationToken)
    {
        if (line.LotId is { } lotId)
        {
            var byId = await stock.FindLotAsync(item.ItemId, lotId, null, companyContext.CompanyId, tx, cancellationToken)
                ?? throw new DomainException(LotRules.RequiredCode, seq);
            StockKeyRules.EnsureLot(item.ItemCd, item.LotManaged, byId.LotNo);
            return byId;
        }
        var lotNo = Upper(line.LotNo) ?? StockKeyRules.System;
        StockKeyRules.EnsureLot(item.ItemCd, item.LotManaged, lotNo);
        return await stock.FindLotAsync(item.ItemId, null, lotNo, companyContext.CompanyId, tx, cancellationToken)
            ?? (lotNo == StockKeyRules.System
                ? throw new InvalidOperationException($"Lot * of item {item.ItemId} does not exist.")
                : throw new DomainException(LotRules.RequiredCode, seq));
    }

    // MM-BR-703, MM-BR-710: a warehouse of the company, in use, and not the consignment warehouse
    private async Task<StockCountWarehouse> WarehouseAsync(long warehouseId, IDbTransaction tx, CancellationToken cancellationToken)
    {
        WarehouseRules.EnsureUserSelectable([warehouseId], await warehouseMasters.FindConsignmentAsync(companyContext.CompanyId, tx, cancellationToken));
        var warehouse = await counts.FindWarehouseAsync(warehouseId, companyContext.CompanyId, tx, cancellationToken);
        return warehouse is { InUse: true } ? warehouse : throw new DomainException(InvalidCode, "warehouseId", warehouseId);
    }

    private async Task<StockCountDto> ReadAsync(long id, IDbTransaction tx, CancellationToken cancellationToken)
    {
        var row = await counts.FindAsync(id, forUpdate: false, companyContext.CompanyId, tx, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await counts.FindLinesAsync(id, companyContext.CompanyId, tx, cancellationToken);
        return new StockCountDto(row.ToSummary(), lines);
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

    private static string? Trim(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? Upper(string? text) => Trim(text)?.ToUpperInvariant();

    private sealed record PreparedSave(StockCountHeader Header, IReadOnlyList<NewStockCountLine> Lines);
}
