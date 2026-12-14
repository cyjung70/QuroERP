using System.Data;
using System.Globalization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.Lots;

namespace QuroErp.Application.Mm.Inventory;

/// <summary>
/// One stock change asked by a document line. Qty is signed (+ in, − out). Price null means the item's moving
/// average cost at that moment (issues); receipts pass their price. LocationId names a Location of the warehouse, null is
/// Location '*' (MM-BR-713). LotId or LotNo names a lot of the item, neither is Lot '*' (MM-BR-363), except that a purchase
/// receipt (GR) of a lot-managed item without one gets a new automatic lot (MM-BR-353, MM-BR-365) and a decrease of a
/// lot-managed item without one is refused (MM-BR-355). A price difference (PV) has
/// Qty 0 and the value change in Amount; a vendor return (VR) passes the original receipt price. SetItemId names the Kit a
/// component moves for when the caller moves the component itself (a sales return of a Kit line, SD-BR-555, MM-BR-007).
/// </summary>
public sealed record StockMovementRequest(
    string MovType, DateOnly DocumentDt, long ItemId, long WarehouseId, decimal Qty,
    decimal? Price = null, string? RefKey = null, int? RefSeq = null, long? LotId = null, string? LotNo = null,
    decimal? Amount = null, long? LocationId = null, long? PalletId = null, long? SetItemId = null);

/// <summary>
/// Posts stock movements for every stock document (inventory.md, AS IS receipt_inv, issue_inv, insert_inv, update_inv).
/// Runs in the caller's transaction so the document, its lines and its movements are saved together
/// (AGENTS.md §5.8). Any exception must roll the whole document back (MM-BR-603).
/// </summary>
public sealed class InventoryService(
    IInventoryRepository inventory,
    IInventorySettingRepository settings,
    ISetComponentRepository sets,
    DocumentNumberService numbers,
    ICompanyReferenceRepository references,
    ICompanyContext company)
{
    private readonly List<(IDbTransaction Transaction, GoodsMovement Movement, bool Reversal)> _written = [];

    /// <summary>
    /// The movements written in the transaction, and forgets every movement noted so far: a business service takes them after its
    /// save for its posting events (posting-events.md), the reversals for the reversal event and the new movements for the new
    /// event. Movements of another transaction (one that failed) are dropped.
    /// </summary>
    public WrittenMovements TakeWritten(IDbTransaction transaction)
    {
        var mine = _written.Where(w => w.Transaction == transaction).ToList();
        _written.Clear();
        return new WrittenMovements(
            [.. mine.Where(w => !w.Reversal).Select(w => w.Movement)], [.. mine.Where(w => w.Reversal).Select(w => w.Movement)]);
    }

    /// <summary>
    /// Posts original movements. Service items are skipped and set items are expanded into their components, which use
    /// Location and Lot '*' (MM-BR-007, MM-BR-008). A price difference (PV) changes only the item's stock value and moving average
    /// cost: no stock, Location, lot or negative stock check, and a date in a closed month moves to the first open day
    /// (MM-BR-005, MM-BR-759). A vendor return (VR) is an issue at the price asked, checked like any issue (MM-BR-602, MM-BR-356,
    /// MM-BR-785).
    /// </summary>
    /// <exception cref="ArgumentException">A VR without a price, or a PV or VR of a set item (sets are not bought).</exception>
    /// <exception cref="QuroErp.Domain.Common.DomainException">
    /// MM-E-002 closed month, MM-E-606 wrong sign or zero qty, MM-E-001 not enough stock in DENY mode,
    /// MM-E-009 / MM-E-010 negative balance on a later date or at a month end (a set component error ends with the
    /// set item code), SD-E-509 a set with no components, SD-E-518 a Kit component with Lot or Location management whose
    /// balances do not cover its decrease, MM-E-916 a decrease that is not a Pallet line taking stock its key's ACTIVE Pallets
    /// hold, MM-E-713 a Location the line cannot use, MM-E-363 a lot other than
    /// '*' for an item without lot management, MM-E-352 a bad lot number, MM-E-355 (line number: the request's RefSeq) a
    /// decrease of a lot-managed item without a lot or from a lot the item does not have, MM-E-356 / MM-E-714 a Location or lot balance below zero or a lot movement dated before lot management started.
    /// </exception>
    /// <exception cref="ConcurrencyException">A set's components changed between reading and locking.</exception>
    public async Task<IReadOnlyList<GoodsMovement>> PostAsync(
        IReadOnlyList<StockMovementRequest> requests, string user, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var companyId = company.CompanyId;
        var closeYearMonth = await inventory.GetCloseYearMonthAsync(companyId, transaction, cancellationToken);
        requests = [.. requests.Select(r => MovementType.IsAmountOnly(r.MovType)
            ? r with { DocumentDt = InventoryClosing.OpenDateFor(closeYearMonth, r.DocumentDt) }
            : r)];
        foreach (var request in requests)
        {
            if (request.MovType == MovementType.VendorReturn && request.Price is null)
            {
                throw new ArgumentException("A vendor return posts at the original receipt price.", nameof(requests));
            }
            InventoryClosing.EnsureOpen(closeYearMonth, request.DocumentDt);
        }

        // inventory.md step 0: read the components first, then lock every item row in one pass in id order so two
        // documents cannot lock the same rows in a different order. Saving a Kit's components locks the Kit row too. Only a Kit
        // expands; a Set moves its own stock (MM-BR-007, SD-BR-513)
        var requestIds = requests.Select(r => r.ItemId).Distinct().ToList();
        var read = await sets.GetComponentsAsync(requestIds, companyId, transaction, cancellationToken);
        var items = await LockItemsAsync(requestIds.Concat(read.Select(c => c.ComponentItemId)), companyId, transaction, cancellationToken);
        var setIds = requestIds.Where(id => items[id].IsKit).ToList();
        var components = setIds.Count == 0
            ? []
            : await sets.GetComponentsAsync(setIds, companyId, transaction, cancellationToken);
        if (!SameComponents(read.Where(c => setIds.Contains(c.SetItemId)), components))
        {
            throw new ConcurrencyException();
        }

        var lines = new List<Line>();
        foreach (var (request, index) in requests.Select((r, i) => (r, i)))
        {
            var item = items[request.ItemId];
            // MM-BR-355: errors name the document line, the request's line number or else its place among the requests
            var lineNo = request.RefSeq ?? index + 1;
            var amountOnly = MovementType.IsAmountOnly(request.MovType);
            if (!item.IsKit)
            {
                lines.Add(new Line(request.ItemId, request.WarehouseId, request.DocumentDt, request.MovType, "", request.Qty,
                    request.LocationId, request.LotId, request.LotNo, false, amountOnly,
                    stock => GoodsMovement.Create(
                        request.MovType, request.DocumentDt, request.ItemId, request.WarehouseId, request.Qty,
                        request.Price ?? stock.MovingAverageCost, request.RefKey, request.RefSeq, request.SetItemId, request.Amount),
                    PalletId: request.PalletId, LineNo: lineNo));
                continue;
            }
            if (amountOnly || request.MovType == MovementType.VendorReturn)
            {
                throw new ArgumentException($"Kit item {item.ItemCd} is not bought, so it has no {request.MovType} movement.", nameof(requests));
            }
            // Components move at their own moving average cost and remember the Kit (MM-BR-007). Split builds the movement of
            // any part of the qty, for the FIFO allocation of the component's Locations and Lots (SD-BR-518)
            foreach (var (componentId, qty) in SetComponent.Expand(item.ItemCd, request.Qty, components.Where(c => c.SetItemId == item.ItemId)))
            {
                Func<ItemStock, GoodsMovement> Split(decimal part) => stock => GoodsMovement.Create(
                    request.MovType, request.DocumentDt, componentId, request.WarehouseId, part,
                    stock.MovingAverageCost, request.RefKey, request.RefSeq, item.ItemId);
                lines.Add(new Line(componentId, request.WarehouseId, request.DocumentDt, request.MovType, item.ItemCd, qty,
                    null, null, null, false, false, Split(qty), Split, LineNo: lineNo));
            }
        }

        var stockLines = lines.Where(l => items[l.ItemId].IsStockManaged).ToList();
        var posted = await ApplyAsync(stockLines, items, closeYearMonth, user, companyId, transaction, cancellationToken);
        _written.AddRange(posted.Select(m => (transaction, m, false)));
        return posted;
    }

    /// <summary>
    /// Cancels movements: each gets a reversal dated reversalDt with the same type, price, Location and lot and the opposite
    /// sign (MM-BR-601, MM-BR-355). A reversal that decreases stock (e.g. a receipt reversal) is checked like an issue
    /// (MM-BR-602). A price difference (PV) reversal negates the amount and, like the original, moves out of a closed month
    /// (MM-BR-759).
    /// </summary>
    /// <exception cref="QuroErp.Domain.Common.DomainException">
    /// MM-E-002 closed month, MM-E-606 already reversed or a reversal, MM-E-001 not enough stock in DENY mode,
    /// MM-E-009 / MM-E-010 negative balance on a later date or at a month end (a set component error ends with the
    /// set item code), MM-E-356 / MM-E-714 a Location or lot balance below zero.
    /// </exception>
    public Task<IReadOnlyList<GoodsMovement>> ReverseAsync(
        IReadOnlyList<long> movementIds, DateOnly reversalDt, string user, IDbTransaction transaction, CancellationToken cancellationToken) =>
        ReverseAsync(movementIds, _ => reversalDt, ReversalSide.All, user, transaction, cancellationToken);

    /// <summary>
    /// MM-BR-601, an edit of a saved document: like <see cref="ReverseAsync(IReadOnlyList{long}, DateOnly, string, IDbTransaction, CancellationToken)"/>,
    /// but each reversal is dated its original's date, so the old and the new content net on that day. Side picks the movements
    /// this call reverses; the others are left for a later call. An edit reverses the Decreases (old issues), posts its new lines
    /// and then reverses the Increases (old receipts), so no step leaves a balance below both the old and the new content.
    /// </summary>
    /// <exception cref="QuroErp.Domain.Common.DomainException">
    /// MM-E-002 when an original's month is closed (MM-BR-004); a price difference (PV) moves to the first open day instead
    /// (MM-BR-759). The other errors as for a reversal dated today.
    /// </exception>
    public Task<IReadOnlyList<GoodsMovement>> ReverseOnOriginalDatesAsync(
        IReadOnlyList<long> movementIds, ReversalSide side, string user, IDbTransaction transaction, CancellationToken cancellationToken) =>
        ReverseAsync(movementIds, m => m.DocumentDt, side, user, transaction, cancellationToken);

    private async Task<IReadOnlyList<GoodsMovement>> ReverseAsync(
        IReadOnlyList<long> movementIds, Func<GoodsMovement, DateOnly> dateOf, ReversalSide side, string user, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        if (movementIds.Count == 0)
        {
            return [];
        }
        var companyId = company.CompanyId;
        var closeYearMonth = await inventory.GetCloseYearMonthAsync(companyId, transaction, cancellationToken);

        var saved = (await inventory.LockMovementsAsync(movementIds, companyId, transaction, cancellationToken)).ToDictionary(s => s.Movement.Id);
        var reversedNow = new HashSet<long>();
        var reversals = new List<GoodsMovement>();
        foreach (var id in movementIds)
        {
            var original = saved.GetValueOrDefault(id) ?? throw new InvalidOperationException($"Goods movement {id} does not exist.");
            if (!side.Takes(original.Movement.Qty))
            {
                continue;
            }
            var amountOnly = MovementType.IsAmountOnly(original.Movement.MovType);
            var reversalDt = dateOf(original.Movement);
            if (!amountOnly)
            {
                InventoryClosing.EnsureOpen(closeYearMonth, reversalDt);
            }
            // The same id twice in one call is a second reversal
            reversals.Add(original.Movement.Reverse(
                amountOnly ? InventoryClosing.OpenDateFor(closeYearMonth, reversalDt) : reversalDt, original.Reversed || !reversedNow.Add(id)));
        }
        if (reversals.Count == 0)
        {
            return [];
        }

        // Set rows are locked with the components, in the same id order as posting, for the set code in errors
        var items = await LockItemsAsync(
            reversals.Select(r => r.ItemId).Concat(reversals.Where(r => r.SetItemId is not null).Select(r => r.SetItemId!.Value)),
            companyId, transaction, cancellationToken);
        var lines = reversals.Select(r => new Line(
            r.ItemId, r.WarehouseId, r.DocumentDt, r.MovType, r.SetItemId is { } setId ? items[setId].ItemCd : "", r.Qty,
            r.LocationId, r.LotId, null, true, MovementType.IsAmountOnly(r.MovType), _ => r, PalletId: r.PalletId, LineNo: r.RefSeq ?? 0)).ToList();
        var written = await ApplyAsync(lines, items, closeYearMonth, user, companyId, transaction, cancellationToken);
        _written.AddRange(written.Select(m => (transaction, m, true)));
        return written;
    }

    // MM-BR-603: ① lock on-hand ② on-hand check ③ point-in-time and month-end check ④ update on-hand, item and ledger
    private async Task<IReadOnlyList<GoodsMovement>> ApplyAsync(
        IReadOnlyList<Line> lines, Dictionary<long, ItemStock> items, string? closeYearMonth, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var mode = StockPolicy.ModeOrDefault((await settings.GetAsync(companyId, transaction, cancellationToken))?.NegativeStockMode);
        await EnsureSameCompanyAsync(lines, companyId, transaction, cancellationToken);

        // Lock in a fixed order so two documents touching the same rows cannot deadlock. The ('*', '*') row of each item +
        // warehouse comes first: saves of the same item + warehouse wait there, before any other row of it
        var onHand = new Dictionary<(long ItemId, long WarehouseId), OnHandRow>();
        foreach (var key in lines.Select(l => (l.ItemId, l.WarehouseId)).Distinct().Order())
        {
            onHand[key] = await inventory.LockOnHandAsync(key.ItemId, key.WarehouseId, user, companyId, transaction, cancellationToken)
                ?? throw new InvalidOperationException($"Item {key.ItemId} or warehouse {key.WarehouseId} is not of the company.");
        }
        var qty = onHand.ToDictionary(e => e.Key, e => e.Value.OnHandQty);
        lines = await AllocateKitComponentsAsync(lines, items, onHand, companyId, transaction, cancellationToken);

        // The Location and lot of every line, then their mm_onhand rows locked in (item, warehouse, Location, Lot) order
        // (MM-BR-714). A price difference changes the item's value only, so it has neither (MM-BR-360)
        var keys = new List<StockKey?>(lines.Count);
        foreach (var line in lines)
        {
            keys.Add(line.AmountOnly
                ? null
                : await ResolveKeyAsync(line, items[line.ItemId], onHand[(line.ItemId, line.WarehouseId)].WarehouseCode, user, companyId, transaction, cancellationToken));
        }
        var keyQty = new Dictionary<(long ItemId, long WarehouseId, long LocationId, long LotId), decimal>();
        foreach (var key in lines.Zip(keys).Where(p => p.Second is not null)
                     .Select(p => (p.First.ItemId, p.First.WarehouseId, p.Second!.Location.Id, p.Second.Lot.Id)).Distinct().Order())
        {
            keyQty[key] = await inventory.LockKeyOnHandAsync(key.ItemId, key.WarehouseId, key.Item3, key.Item4, user, companyId, transaction, cancellationToken);
        }
        var keyStart = new Dictionary<(long, long, long, long), decimal>(keyQty);

        var lastClosedMonthEnd = InventoryClosing.LastClosedMonthEnd(closeYearMonth);
        var documentNos = await numbers.NextAsync(
            DocumentNumberFormat.GoodsMovement, lines.Select(l => l.DocumentDt).ToList(), user, transaction, cancellationToken);
        var posted = new List<GoodsMovement>(lines.Count);
        foreach (var ((line, documentNo), stockKey) in lines.Zip(documentNos).Zip(keys))
        {
            var key = (line.ItemId, line.WarehouseId);
            var item = items[line.ItemId];
            var warehouseCode = onHand[key].WarehouseCode;
            var movement = line.Build(item);
            // A price difference does not change the quantity, so there is nothing to check (MM-BR-602)
            movement.NegativeStock = !line.AmountOnly
                && StockPolicy.CheckOnHand(mode, qty[key], movement.Qty, item.ItemCd, warehouseCode, line.SetItemCd);
            if (movement.Qty < 0)
            {
                // Earlier lines of this document are already in the ledger, so they count
                var (opening, balances) = await inventory.GetDailyBalancesAsync(
                    line.ItemId, line.WarehouseId, lastClosedMonthEnd, movement.DocumentDt, companyId, transaction, cancellationToken);
                movement.NegativeStock |= PointInTimeStock.Check(
                    mode, movement.DocumentDt, movement.Qty, opening, balances, item.ItemCd, warehouseCode, line.SetItemCd);
            }
            if (stockKey is { Location: var location, Lot: var lot })
            {
                var stockKeyId = (line.ItemId, line.WarehouseId, location.Id, lot.Id);
                LotRules.EnsureManagedFrom(
                    movement.DocumentDt, item.LotManagedFrom, item.ItemCd, warehouseCode, location.LocationCode, lot.LotNo, keyQty[stockKeyId]);
                // MM-BR-714, MM-BR-356: a Location or lot other than '*' whatever the negative stock mode is, ('*', '*') in DENY
                if (movement.Qty < 0 && StockKeyRules.MustStayNonNegative(mode, location.LocationCode, lot.LotNo))
                {
                    var daily = await inventory.GetKeyDailyQtyAsync(
                        line.ItemId, line.WarehouseId, location.Id, lot.Id, movement.DocumentDt, companyId, transaction, cancellationToken);
                    StockKeyRules.EnsureBalance(
                        movement.DocumentDt, movement.Qty, keyQty[stockKeyId], daily, item.ItemCd, warehouseCode, location.LocationCode, lot.LotNo);
                }
                keyQty[stockKeyId] += movement.Qty;
                // MM-BR-916: a line that is not a Pallet line takes only the stock outside the key's ACTIVE Pallets
                if (movement.Qty < 0 && line.PalletId is null)
                {
                    var palletQty = await inventory.GetKeyPalletQtyAsync(
                        line.ItemId, line.WarehouseId, location.Id, lot.Id, companyId, transaction, cancellationToken);
                    if (palletQty > 0)
                    {
                        PalletRules.EnsurePalletsCovered(
                            item.ItemCd, warehouseCode, location.LocationCode, lot.LotNo, keyQty[stockKeyId], palletQty);
                    }
                }
                movement.LocationId = location.Id;
                movement.LotId = lot.Id;
                movement.PalletId = line.PalletId;
            }
            qty[key] += movement.Qty;
            item.Apply(movement.Qty, movement.Amount, movement.Prc, MovementType.RecalculatesCost(movement.MovType, movement.Qty));
            movement.DocumentNo = documentNo;
            await inventory.InsertMovementAsync(movement, user, companyId, transaction, cancellationToken);
            posted.Add(movement);
        }

        foreach (var ((itemId, warehouseId, locationId, lotId), keyOnHandQty) in keyQty)
        {
            var change = keyOnHandQty - keyStart[(itemId, warehouseId, locationId, lotId)];
            if (change != 0)
            {
                await inventory.AddOnHandAsync(itemId, warehouseId, locationId, lotId, change, user, companyId, transaction, cancellationToken);
            }
        }
        foreach (var itemId in lines.Select(l => l.ItemId).Distinct())
        {
            await inventory.UpdateItemStockAsync(items[itemId], user, companyId, transaction, cancellationToken);
        }
        return posted;
    }

    // SD-BR-518, MM-BR-007: a Kit component decrease of an item with Lot or Location management takes its Locations and Lots
    // in FIFO order (MM-BR-716), one line per part; short stock stops the save (SD-E-518). The item rows are locked, so the
    // balances cannot change meanwhile; earlier lines of the document take their part first. Other components stay on
    // ('*', '*') and follow the negative stock mode, and an increase (a Kit return) goes to ('*', '*') like other receipts (MM-BR-365)
    private async Task<IReadOnlyList<Line>> AllocateKitComponentsAsync(
        IReadOnlyList<Line> lines, Dictionary<long, ItemStock> items, Dictionary<(long ItemId, long WarehouseId), OnHandRow> onHand,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        bool Allocated(Line line) =>
            line.Split is not null && line.Qty < 0 && items[line.ItemId] is { } item && (item.LotManaged || item.LocationManaged);
        if (!lines.Any(Allocated))
        {
            return lines;
        }

        var balances = new Dictionary<(long, long, DateOnly), List<StockBalance>>();
        var allocated = new List<Line>(lines.Count);
        foreach (var line in lines)
        {
            if (!Allocated(line))
            {
                allocated.Add(line);
                continue;
            }
            var key = (line.ItemId, line.WarehouseId, line.DocumentDt);
            if (!balances.TryGetValue(key, out var left))
            {
                left = [.. await inventory.FindKeyBalancesAsync(line.ItemId, line.WarehouseId, line.DocumentDt, companyId, transaction, cancellationToken)];
                balances[key] = left;
            }
            var picks = SetComponent.AllocateFifo(
                line.SetItemCd, items[line.ItemId].ItemCd, onHand[(line.ItemId, line.WarehouseId)].WarehouseCode, left, -line.Qty);
            foreach (var pick in picks)
            {
                var index = left.FindIndex(b => b.LocationId == pick.LocationId && b.LotId == pick.LotId);
                left[index] = left[index] with { Qty = left[index].Qty - pick.Qty };
                allocated.Add(line with { Qty = -pick.Qty, LocationId = pick.LocationId, LotId = pick.LotId, Build = line.Split!(-pick.Qty) });
            }
        }
        return allocated;
    }

    // MM-BR-713, MM-BR-363, MM-BR-353, MM-BR-355, MM-BR-365: the Location and lot of one line. A reversal takes the original's
    // without checks: it puts back what the original did
    private async Task<StockKey> ResolveKeyAsync(
        Line line, ItemStock item, string warehouseCode, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var location = await inventory.FindLocationAsync(line.WarehouseId, line.LocationId, companyId, transaction, cancellationToken);
        if (!line.Reversal)
        {
            StockKeyRules.EnsureLocation(item.ItemCd, item.LocationManaged, line.WarehouseId, warehouseCode, location,
                line.LocationId?.ToString(CultureInfo.InvariantCulture) ?? StockKeyRules.System);
        }
        return new StockKey(
            location ?? throw new InvalidOperationException($"Location {line.LocationId} does not exist."),
            await ResolveLotAsync(line, item, user, companyId, transaction, cancellationToken));
    }

    // The item row is locked, so automatic numbering cannot race
    private async Task<LotRef> ResolveLotAsync(Line line, ItemStock item, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (line.Reversal)
        {
            return await inventory.FindLotAsync(item.ItemId, line.LotId, line.LotId is null ? StockKeyRules.System : null, companyId, transaction, cancellationToken)
                ?? throw new InvalidOperationException($"Lot {line.LotId} of item {item.ItemId} does not exist.");
        }
        if (line.LotId is { } lotId)
        {
            var lot = await inventory.FindLotAsync(item.ItemId, lotId, null, companyId, transaction, cancellationToken);
            if (lot is null && line.Qty < 0)
            {
                throw new DomainException(LotRules.RequiredCode, line.LineNo);
            }
            if (lot is null)
            {
                throw new DomainException(LotRules.InvalidNumberCode, item.ItemCd, lotId);
            }
            StockKeyRules.EnsureLot(item.ItemCd, item.LotManaged, lot.LotNo);
            return lot;
        }

        var number = line.LotNo?.Trim().ToUpperInvariant();
        // MM-BR-355, MM-BR-363: a decrease of a lot-managed item names its lot; '*' is a lot the user can choose
        LotRules.EnsureDecreaseLot(line.LineNo, item.LotManaged, line.Qty, !string.IsNullOrEmpty(number));
        if (string.IsNullOrEmpty(number) || number == StockKeyRules.System)
        {
            // MM-BR-353, MM-BR-365: only a purchase receipt of a lot-managed item numbers a new lot; everything else uses '*'
            if (line.Qty > 0 && line.MovType == MovementType.GoodsReceipt && item.LotManaged && string.IsNullOrEmpty(number))
            {
                var autoNo = LotRules.AutoNumber(line.DocumentDt, await inventory.GetLastAutoLotSeqAsync(
                    item.ItemId, LotRules.AutoNumberPrefix(line.DocumentDt), companyId, transaction, cancellationToken));
                return await inventory.EnsureLotAsync(item.ItemId, autoNo, line.DocumentDt, user, companyId, transaction, cancellationToken);
            }
            return await inventory.FindLotAsync(item.ItemId, null, StockKeyRules.System, companyId, transaction, cancellationToken)
                ?? throw new InvalidOperationException($"Lot * of item {item.ItemId} does not exist.");
        }
        StockKeyRules.EnsureLot(item.ItemCd, item.LotManaged, number);
        if (line.Qty < 0)
        {
            // A decrease takes one existing lot of the item
            return await inventory.FindLotAsync(item.ItemId, null, number, companyId, transaction, cancellationToken)
                ?? throw new DomainException(LotRules.RequiredCode, line.LineNo);
        }
        var lotNo = LotRules.NormalizeNumber(item.ItemCd, number)!;
        if (line.MovType != MovementType.GoodsReceipt)
        {
            // MM-BR-365: only a purchase receipt makes a lot; another receipt names one the item already has (a return's original)
            return await inventory.FindLotAsync(item.ItemId, null, lotNo, companyId, transaction, cancellationToken)
                ?? throw new DomainException(LotRules.InvalidNumberCode, item.ItemCd, lotNo);
        }
        // A typed number of a purchase receipt line, until the receipt numbers every lot itself (TASK-CORE-073)
        return await inventory.EnsureLotAsync(item.ItemId, lotNo, line.DocumentDt, user, companyId, transaction, cancellationToken);
    }

    private async Task<Dictionary<long, ItemStock>> LockItemsAsync(IEnumerable<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var ids = itemIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }
        var items = (await inventory.LockItemsAsync(ids, companyId, transaction, cancellationToken)).ToDictionary(i => i.ItemId);
        var missing = ids.Where(id => !items.ContainsKey(id)).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"Items {string.Join(", ", missing)} do not exist.");
        }
        return items;
    }

    // inventory.md: the item, warehouse, Location, Lot and Pallet of a movement are of the signed-in company (TASK-CORE-091). Items,
    // Locations and Lots are read with the company, so another company's one is not found; warehouses and Pallets are checked
    // here, before any row is locked or made
    private async Task EnsureSameCompanyAsync(
        IReadOnlyList<Line> lines, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var warehouses = await references.FindMissingAsync(
            CompanyReference.Warehouse, [.. lines.Select(l => l.WarehouseId).Distinct()], companyId, transaction, cancellationToken);
        if (warehouses.Count > 0)
        {
            throw new InvalidOperationException($"Warehouses {string.Join(", ", warehouses)} do not exist.");
        }
        var palletIds = lines.Where(l => l.PalletId is not null).Select(l => l.PalletId!.Value).Distinct().ToList();
        var pallets = palletIds.Count == 0
            ? []
            : await references.FindMissingAsync(CompanyReference.Pallet, palletIds, companyId, transaction, cancellationToken);
        if (pallets.Count > 0)
        {
            throw new InvalidOperationException($"Pallets {string.Join(", ", pallets)} do not exist.");
        }
    }

    private static bool SameComponents(IEnumerable<SetComponent> read, IEnumerable<SetComponent> locked) =>
        read.OrderBy(c => c.SetItemId).ThenBy(c => c.ComponentItemId)
            .SequenceEqual(locked.OrderBy(c => c.SetItemId).ThenBy(c => c.ComponentItemId));

    private sealed record StockKey(StockLocation Location, LotRef Lot);

    // Build runs at posting time so an issue takes the moving average cost after the lines before it.
    // SetItemCd is the set a component line came from, empty otherwise (last arg of stock errors). Qty is the signed change;
    // LocationId, LotId and LotNo are what the caller asked for, or the original key of a reversal. AmountOnly is a price
    // difference (PV). Split builds the movement of a part of a Kit component line (null for other lines). LineNo is the
    // document line errors name (MM-BR-355)
    private sealed record Line(
        long ItemId, long WarehouseId, DateOnly DocumentDt, string MovType, string SetItemCd, decimal Qty, long? LocationId,
        long? LotId, string? LotNo, bool Reversal, bool AmountOnly, Func<ItemStock, GoodsMovement> Build,
        Func<decimal, Func<ItemStock, GoodsMovement>>? Split = null, long? PalletId = null, int LineNo = 0);
}

/// <summary>Which movements a reversal call takes (MM-BR-601): every one, those that took stock out (qty 0 included), or those that brought it in.</summary>
public enum ReversalSide
{
    All,
    Decreases,
    Increases,
}

internal static class ReversalSideExtensions
{
    public static bool Takes(this ReversalSide side, decimal qty) => side switch
    {
        ReversalSide.Decreases => qty <= 0,
        ReversalSide.Increases => qty > 0,
        _ => true,
    };
}

/// <summary>The stock movements a save wrote: new movements, and reversals of earlier ones (opposite quantity and amount).</summary>
public sealed record WrittenMovements(IReadOnlyList<GoodsMovement> Posted, IReadOnlyList<GoodsMovement> Reversals);
