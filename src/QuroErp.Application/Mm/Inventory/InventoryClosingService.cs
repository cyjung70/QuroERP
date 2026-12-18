using System.Data;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Mm.Inventory;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Mm.Inventory;

/// <summary>
/// Inventory month closing (MM-UC-008) and its cancel (MM-UC-030), AS IS run_closing. A calculation makes a DRAFT cost adjustment and
/// changes nothing else; a confirm calculates again under the company row lock, saves the month at the month total average, computes
/// the later moving averages again and moves close_year_month on; a cancel undoes the last closed month (MM-BR-401~421).
/// </summary>
public sealed class InventoryClosingService(
    IInventoryClosingRepository closing,
    IInventorySettingRepository settings,
    DocumentNumberService numbers,
    IBusinessClock clock,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext company,
    IPostingEventPublisher posting)
{
    public const string InvalidCode = "Common-E-002";
    public const string NotFoundCode = "Common-E-006";

    /// <summary>MM-BR-406: the last closed month, the next target month, the DRAFT and the edit setting.</summary>
    public async Task<InventoryClosingDto> GetAsync(CancellationToken cancellationToken)
    {
        var companyId = company.CompanyId;
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var row = await CompanyAsync(closing.GetCompanyAsync, companyId, tx, cancellationToken);
        var earliest = row.CloseYearMonth is null ? await closing.GetEarliestMovementDateAsync(companyId, tx, cancellationToken) : null;
        var draft = await closing.FindDraftAsync(companyId, tx, cancellationToken);
        var setting = await settings.GetAsync(companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new InventoryClosingDto(
            Display(MonthlyClosing.LastClosedMonth(row.CloseYearMonth)),
            Display(MonthlyClosing.NextTargetMonth(row.CloseYearMonth, earliest)),
            draft is null ? null : new CostAdjustmentDraftDto(draft.Id, draft.AdjustNo, MonthlyClosing.Display(draft.YearMonth), draft.CalculatedAt),
            setting?.AllowCostAdjustmentEdit ?? false);
    }

    /// <summary>
    /// MM-BR-416: checks the target month (MM-BR-402, MM-BR-407, MM-BR-408), computes it and saves a new DRAFT cost adjustment in place
    /// of any DRAFT there was. Movements, month rows and close_year_month do not change.
    /// </summary>
    /// <exception cref="ConcurrencyException">409 Common-E-004 when yearMonth is not the target month.</exception>
    /// <exception cref="DomainException">422 Common-E-002 a bad month, MM-E-401, MM-E-402, MM-E-407, MM-E-408.</exception>
    public async Task<CalculateClosingResult> CalculateAsync(CalculateClosingRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var month = ParseMonth(request.YearMonth, "yearMonth");
        var companyId = company.CompanyId;
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var row = await CompanyAsync(closing.LockCompanyAsync, companyId, tx, cancellationToken);
        var target = await TargetAsync(row, month, companyId, tx, cancellationToken);
        var (calculation, _) = await ComputeAsync(row, target, companyId, tx, cancellationToken);

        await closing.DeleteDraftsAsync(companyId, tx, cancellationToken);
        var adjustNo = await numbers.NextAsync(DocumentNumberFormat.CostAdjustment, MonthlyClosing.FirstDay(target), user, tx, cancellationToken);
        var id = await closing.InsertDraftAsync(adjustNo, target, calculation.Lines, user, companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new CalculateClosingResult(id, adjustNo);
    }

    /// <summary>
    /// MM-BR-418: under the company row lock, checks again and computes the month again; only when the lines are the DRAFT's does it fill
    /// the month averages into the ledger, save the month rows with the edited differences (MM-BR-421), compute the later moving
    /// averages from them (MM-BR-413), move close_year_month to the next month and confirm the document (MM-BR-402, MM-BR-419).
    /// </summary>
    /// <exception cref="ConcurrencyException">409 Common-E-004 when yearMonth is not the target month.</exception>
    /// <exception cref="ConflictException">409 MM-E-419 not a DRAFT of the target month, MM-E-418 the month changed since the calculation.</exception>
    /// <exception cref="DomainException">422 Common-E-002 a bad month, MM-E-401, MM-E-402, MM-E-407, MM-E-408.</exception>
    public async Task<CloseInventoryResult> CloseAsync(CloseInventoryRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var month = ParseMonth(request.YearMonth, "yearMonth");
        var companyId = company.CompanyId;
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var row = await CompanyAsync(closing.LockCompanyAsync, companyId, tx, cancellationToken);
        var target = await TargetAsync(row, month, companyId, tx, cancellationToken);
        var document = await closing.FindCostAdjustmentAsync(request.CostAdjustmentId, forUpdate: true, companyId, tx, cancellationToken);
        if (document is null || document.Status != CostAdjustmentStatus.Draft || document.YearMonth != target)
        {
            throw new ConflictException(MonthlyClosing.NotDraftCode);
        }

        var (calculation, movements) = await ComputeAsync(row, target, companyId, tx, cancellationToken);
        var lines = await closing.GetLinesAsync(document.Id, companyId, tx, cancellationToken);
        if (!MonthlyClosing.SameLines([.. lines.Select(l => l.Values)], calculation.Lines))
        {
            throw new ConflictException(MonthlyClosing.ChangedCode);
        }
        var (rows, diffWarehouses) = MonthlyClosing.ApplyAdjustments(
            calculation.Rows, lines.Select(l => (l.ItemId, l.CalcAdjustAmt, l.AdjustAmt)));

        await closing.SetPeriodAveragesAsync(calculation.PeriodAverages, user, companyId, tx, cancellationToken);
        await closing.DeleteMonthRowsAsync(target, companyId, tx, cancellationToken);
        await closing.InsertMonthRowsAsync(target, rows, user, companyId, tx, cancellationToken);
        var starts = rows.GroupBy(r => r.ItemId)
            .Select(g => CostReplay.Start(g.Key, g.First().ItemCd, g.Sum(r => r.BalQty), g.Sum(r => r.BalAmt), g.First().PeriodAvgPrc))
            .ToList();
        await ReplayAsync(starts, MonthlyClosing.FirstDay(MonthlyClosing.Next(target)), user, companyId, tx, cancellationToken);
        await closing.SetCloseYearMonthAsync(MonthlyClosing.Next(target), user, companyId, tx, cancellationToken);
        await closing.ConfirmAsync(document.Id, diffWarehouses, user, companyId, tx, cancellationToken);
        // posting-events.md 5.1: the month average adjustment of every item + warehouse
        var adjustments = MonthlyClosing.StockAdjustments(
            movements, calculation.PeriodAverages, diffWarehouses, lines.Select(l => (l.ItemId, l.CalcAdjustAmt, l.AdjustAmt)));
        await posting.PublishAsync(
            MonthEvent(PostingEventTypes.MonthClosed, document.Id, document.AdjustNo, target, adjustments, 1), user, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new CloseInventoryResult(MonthlyClosing.Display(target), document.AdjustNo);
    }

    /// <summary>
    /// MM-BR-403: under the company row lock, removes the last closed month's rows and month averages, computes the moving averages
    /// again from the month's first day starting at the closing before it (or from the start), moves close_year_month back (null when
    /// it was the first closed month), cancels the month's CONFIRMED cost adjustment and deletes any DRAFT (MM-BR-413, MM-BR-419).
    /// </summary>
    /// <exception cref="ConcurrencyException">409 Common-E-004 when no month is closed or yearMonth is not the last closed month.</exception>
    /// <exception cref="DomainException">422 Common-E-002 a bad month.</exception>
    public async Task<CancelClosingResult> CancelAsync(CancelClosingRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var month = ParseMonth(request.YearMonth, "yearMonth");
        var companyId = company.CompanyId;
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var row = await CompanyAsync(closing.LockCompanyAsync, companyId, tx, cancellationToken);
        var last = MonthlyClosing.LastClosedMonth(row.CloseYearMonth);
        if (last is null || last != month)
        {
            throw new ConcurrencyException();
        }

        var lastRows = await closing.GetMonthRowsAsync(last, companyId, tx, cancellationToken);
        var earlierClosed = await closing.HasClosedMonthBeforeAsync(last, companyId, tx, cancellationToken);
        IReadOnlyList<ClosingOpening> before = earlierClosed
            ? await closing.GetMonthRowsAsync(MonthlyClosing.Previous(last), companyId, tx, cancellationToken)
            : [];
        var reopened = await ReopenedEventAsync(row, last, before, companyId, tx, cancellationToken);
        var prices = earlierClosed
            ? await closing.GetPreviousPricesAsync(last, companyId, tx, cancellationToken)
            : new Dictionary<long, decimal>();
        var starts = lastRows.GroupBy(r => r.ItemId).Select(g =>
        {
            var opening = before.Where(b => b.ItemId == g.Key).ToList();
            return CostReplay.Start(g.Key, g.First().ItemCd, opening.Sum(b => b.Qty), opening.Sum(b => b.Amt), prices.GetValueOrDefault(g.Key));
        }).ToList();

        await closing.DeleteMonthRowsAsync(last, companyId, tx, cancellationToken);
        await closing.ClearPeriodAveragesAsync(MonthlyClosing.FirstDay(last), MonthlyClosing.LastDay(last), user, companyId, tx, cancellationToken);
        // Without an earlier closed month every movement of the item counts from the start
        await ReplayAsync(starts, earlierClosed ? MonthlyClosing.FirstDay(last) : DateOnly.MinValue, user, companyId, tx, cancellationToken);
        await closing.CancelConfirmedAsync(last, user, companyId, tx, cancellationToken);
        await closing.DeleteDraftsAsync(companyId, tx, cancellationToken);
        await closing.SetCloseYearMonthAsync(earlierClosed ? last : null, user, companyId, tx, cancellationToken);
        if (reopened is not null)
        {
            await posting.PublishAsync(reopened, user, tx, cancellationToken);
        }
        await uow.CommitAsync(cancellationToken);
        return new CancelClosingResult(MonthlyClosing.Display(last));
    }

    /// <summary>Cost adjustments, newest first.</summary>
    /// <exception cref="DomainException">422 Common-E-002 for a bad month or status.</exception>
    public async Task<IReadOnlyList<CostAdjustmentSummaryDto>> SearchAsync(CostAdjustmentSearchQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var month = string.IsNullOrWhiteSpace(query.YearMonth) ? null : ParseMonth(query.YearMonth, "yearMonth");
        var status = string.IsNullOrWhiteSpace(query.Status) ? null : query.Status.Trim().ToUpperInvariant();
        if (status is not null && !CostAdjustmentStatus.All.Contains(status))
        {
            throw new DomainException(InvalidCode, "status", query.Status!);
        }
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await closing.SearchAsync(month, status, company.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new CostAdjustmentSummaryDto(
            r.Id, r.AdjustNo, MonthlyClosing.Display(r.YearMonth), r.Status, r.CalculatedAt, r.ConfirmedAt, r.CancelledAt))];
    }

    /// <summary>MM-BR-417: the header and its lines.</summary>
    /// <exception cref="NotFoundException">404 Common-E-006.</exception>
    public async Task<CostAdjustmentDto> GetCostAdjustmentAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// MM-BR-420, MM-BR-421: sets the adjustment amount and reason of a DRAFT line when the setting allows it; the computed adjustment
    /// stays as it is.
    /// </summary>
    /// <exception cref="NotFoundException">404 Common-E-006.</exception>
    /// <exception cref="ConflictException">409 MM-E-419 when the document is not a DRAFT.</exception>
    /// <exception cref="ConcurrencyException">409 Common-E-004 when the line changed since updatedAt.</exception>
    /// <exception cref="DomainException">
    /// 422 MM-E-420 setting off, MM-E-421 no reason, MM-E-422 closing qty 0 or less, Common-E-002 a reason over 200 characters or an
    /// amount with more decimals than the base currency.
    /// </exception>
    public async Task<CostAdjustmentLineDto> UpdateLineAsync(
        long id, long lineId, UpdateCostAdjustmentLineRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var companyId = company.CompanyId;
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var document = await closing.FindCostAdjustmentAsync(id, forUpdate: true, companyId, tx, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        var line = (await closing.GetLinesAsync(id, companyId, tx, cancellationToken)).FirstOrDefault(l => l.Id == lineId)
            ?? throw new NotFoundException(NotFoundCode, lineId);
        if (document.Status != CostAdjustmentStatus.Draft)
        {
            throw new ConflictException(MonthlyClosing.NotDraftCode);
        }
        var allowEdit = (await settings.GetAsync(companyId, tx, cancellationToken))?.AllowCostAdjustmentEdit ?? false;
        var reason = string.IsNullOrWhiteSpace(request.EditReason) ? null : request.EditReason.Trim();
        MonthlyClosing.EnsureEditable(allowEdit, line.CalcAdjustAmt, request.AdjustAmt, reason, line.EndingQty, line.ItemCd);
        if (reason?.Length > MonthlyClosing.MaxReasonLength)
        {
            throw new DomainException(InvalidCode, "editReason", reason.Length);
        }
        var row = await CompanyAsync(closing.GetCompanyAsync, companyId, tx, cancellationToken);
        if (Rounding.DecimalPlaces(request.AdjustAmt) > row.AmountDecimals)
        {
            throw new DomainException(InvalidCode, "adjustAmt", request.AdjustAmt);
        }
        if (!await closing.UpdateLineAsync(id, lineId, request.AdjustAmt, reason, request.UpdatedAt, user, companyId, tx, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var saved = (await closing.GetLinesAsync(id, companyId, tx, cancellationToken)).Single(l => l.Id == lineId);
        await uow.CommitAsync(cancellationToken);
        return ToDto(saved);
    }

    // MM-BR-401: the target month, which the screen must have shown
    private async Task<string> TargetAsync(
        ClosingCompanyRow row, string month, long companyId, IDbTransaction tx, CancellationToken cancellationToken)
    {
        var earliest = row.CloseYearMonth is null ? await closing.GetEarliestMovementDateAsync(companyId, tx, cancellationToken) : null;
        var target = MonthlyClosing.TargetMonth(row.CloseYearMonth, earliest);
        if (target != month)
        {
            throw new ConcurrencyException();
        }
        return target;
    }

    // posting-events.md 5.1: MonthReopened takes back the month's MonthClosed lines with the opposite sign. The month is computed
    // again as it was closed (the same openings, prices and movements) and the confirmed document's edits applied again; null when
    // the month has no confirmed cost adjustment
    private async Task<PostingEvent?> ReopenedEventAsync(
        ClosingCompanyRow row, string month, IReadOnlyList<ClosingOpening> openings, long companyId, IDbTransaction tx,
        CancellationToken cancellationToken)
    {
        var confirmed = await closing.SearchAsync(month, CostAdjustmentStatus.Confirmed, companyId, tx, cancellationToken);
        if (confirmed.Count == 0)
        {
            return null;
        }
        var document = confirmed[0];
        var prices = await closing.GetPreviousPricesAsync(month, companyId, tx, cancellationToken);
        var movements = await closing.GetMovementsAsync(
            MonthlyClosing.FirstDay(month), MonthlyClosing.LastDay(month), companyId, tx, cancellationToken);
        var calculation = MonthlyClosing.Calculate(openings, movements, prices, row.PriceDecimals, row.AmountDecimals);
        var edited = (await closing.GetLinesAsync(document.Id, companyId, tx, cancellationToken))
            .Select(l => (l.ItemId, l.CalcAdjustAmt, l.AdjustAmt)).ToList();
        var (_, diffWarehouses) = MonthlyClosing.ApplyAdjustments(calculation.Rows, edited);
        var adjustments = MonthlyClosing.StockAdjustments(movements, calculation.PeriodAverages, diffWarehouses, edited);
        return MonthEvent(PostingEventTypes.MonthReopened, document.Id, document.AdjustNo, month, adjustments, -1);
    }

    // MonthClosed / MonthReopened of the month's cost adjustment (doc_type CA), dated the month's last day: one STOCK line per item +
    // warehouse in the base currency, the reopening with the opposite sign
    private static PostingEvent MonthEvent(
        string eventType, long id, string adjustNo, string month, IReadOnlyList<StockAdjustment> adjustments, int sign)
    {
        var self = new PostingSource(DocumentNumberFormat.CostAdjustment.Prefix, id, adjustNo);
        return new(eventType, self.DocType, id, adjustNo, MonthlyClosing.LastDay(month), new PostingPayload(
            null, null, null, null, null, null, null,
            [.. adjustments.Select((a, i) => new PostingLine(i + 1, a.ItemId, null, null, null, sign * a.Amt)
            {
                TxItem = PostingTxItems.Stock,
                WarehouseId = a.WarehouseId,
                BaseAmt = sign * a.Amt,
            }.From(self))],
            []));
    }

    // MM-BR-402, MM-BR-408, MM-BR-409~412, MM-BR-407, MM-BR-417: the checks and the computed month with its movements. Nothing is
    // written
    private async Task<(ClosingCalculation Calculation, IReadOnlyList<ClosingMovement> Movements)> ComputeAsync(
        ClosingCompanyRow row, string target, long companyId, IDbTransaction tx, CancellationToken cancellationToken)
    {
        MonthlyClosing.EnsurePastMonth(target, clock.Today());
        MonthlyClosing.EnsureReconciled(await closing.FindReconciliationDiffsAsync(
            MonthlyClosing.LastClosedMonth(row.CloseYearMonth), companyId, tx, cancellationToken));
        IReadOnlyList<ClosingOpening> openings = row.CloseYearMonth is null
            ? []
            : await closing.GetMonthRowsAsync(MonthlyClosing.Previous(target), companyId, tx, cancellationToken);
        var prices = await closing.GetPreviousPricesAsync(target, companyId, tx, cancellationToken);
        var movements = await closing.GetMovementsAsync(
            MonthlyClosing.FirstDay(target), MonthlyClosing.LastDay(target), companyId, tx, cancellationToken);
        var calculation = MonthlyClosing.Calculate(openings, movements, prices, row.PriceDecimals, row.AmountDecimals);
        MonthlyClosing.EnsureNoNegativeEnding(calculation.Rows);
        return (calculation, movements);
    }

    // MM-BR-413: the later moving averages of the items, and their bc_item value and cost, from the given start
    private async Task ReplayAsync(
        List<ItemStock> starts, DateOnly from, string user, long companyId, IDbTransaction tx, CancellationToken cancellationToken)
    {
        if (starts.Count == 0)
        {
            return;
        }
        var movements = (await closing.GetReplayMovementsAsync([.. starts.Select(s => s.ItemId)], from, companyId, tx, cancellationToken))
            .ToLookup(m => m.ItemId, m => m.Movement);
        var changed = new List<ReplayedMovement>();
        var items = new List<(long, decimal, decimal)>();
        foreach (var start in starts)
        {
            var (moved, item) = CostReplay.Run(start, movements[start.ItemId]);
            changed.AddRange(moved);
            items.Add((start.ItemId, item.StockValue, item.MovingAverageCost));
        }
        await closing.UpdateMovementCostsAsync(changed, user, companyId, tx, cancellationToken);
        await closing.UpdateItemCostsAsync(items, user, companyId, tx, cancellationToken);
    }

    private async Task<CostAdjustmentDto> ReadAsync(long id, IDbTransaction tx, CancellationToken cancellationToken)
    {
        var companyId = company.CompanyId;
        var document = await closing.FindCostAdjustmentAsync(id, forUpdate: false, companyId, tx, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await closing.GetLinesAsync(id, companyId, tx, cancellationToken);
        return new CostAdjustmentDto(
            document.Id, document.AdjustNo, MonthlyClosing.Display(document.YearMonth), document.Status, document.CalculatedAt,
            document.CalculatedBy, document.ConfirmedAt, document.ConfirmedBy, document.CancelledAt, document.CancelledBy,
            [.. lines.Select(ToDto)]);
    }

    private static CostAdjustmentLineDto ToDto(CostAdjustmentLineRow l) => new(
        l.Id, l.ItemId, l.ItemCd, l.ItemName, l.IssueQty, l.MovingAvgAmt, l.PeriodAvgPrc, l.PeriodAvgAmt, l.CalcAdjustAmt, l.AdjustAmt,
        l.EditReason, l.EndingQty, l.DiffWarehouseCode, l.UpdatedAt);

    private static async Task<ClosingCompanyRow> CompanyAsync(
        Func<long, IDbTransaction, CancellationToken, Task<ClosingCompanyRow?>> read, long companyId, IDbTransaction tx,
        CancellationToken cancellationToken) =>
        await read(companyId, tx, cancellationToken) ?? throw new InvalidOperationException($"Company {companyId} does not exist.");

    private static string ParseMonth(string? value, string field) =>
        MonthlyClosing.Parse(value) ?? throw new DomainException(InvalidCode, field, value ?? "");

    private static string? Display(string? yearMonth) => yearMonth is null ? null : MonthlyClosing.Display(yearMonth);
}
