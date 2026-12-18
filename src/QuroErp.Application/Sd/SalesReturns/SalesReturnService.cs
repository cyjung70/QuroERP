using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Sd.CreditMemos;
using QuroErp.Application.Sd.SalesInvoices;
using QuroErp.Contracts.Sd.SalesReturns;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Sd.CreditMemos;
using QuroErp.Domain.Sd.SalesReturns;
using QuroErp.Domain.Sd.Shipments;

namespace QuroErp.Application.Sd.SalesReturns;

/// <summary>
/// Sales returns (SD-UC-052): list, find, the shipment lines to take, save and void. One save is one transaction: header, lines,
/// number, the RT receipts at the shipment's issue cost, the shipment lines' returned and unbilled qty and the Credit Memo of the
/// billed qty (SD-BR-552, SD-BR-555~557). A saved return is never changed, only voided (SD-BR-559).
/// </summary>
public sealed class SalesReturnService(
    ISalesReturnRepository returns,
    ITaxRepository taxes,
    ITaxRateProvider taxRates,
    ILocalizationRepository localization,
    InventoryService inventory,
    DocumentNumberService numbers,
    IBusinessClock clock,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IPostingEventPublisher posting,
    ISalesInvoicePostingRepository postingDocuments)
{
    /// <summary>The sales return does not exist. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    public async Task<IReadOnlyList<SalesReturnSummaryDto>> SearchAsync(SalesReturnSearchQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await returns.SearchAsync(query, SalesReturnRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return rows;
    }

    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<SalesReturnDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>SD-BR-553, SD-BR-556: the shipment's stock item lines with what is left to return and to bill.</summary>
    public async Task<IReadOnlyList<SalesReturnableLineDto>> ReturnableLinesAsync(long shipmentId, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await returns.FindReturnableLinesAsync(shipmentId, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new SalesReturnableLineDto(
            r.ShipmentLineId, r.ShipSeq, r.ItemId, r.ItemCd, r.ItemName, r.Unit, r.WarehouseId, r.WarehouseCode, r.LotNo, r.LotManaged,
            r.ShipQty, r.ReturnedQty, r.ShipQty - r.ReturnedQty, Math.Max(0m, r.ShipQty - r.BilledQty - r.ReturnedUnbilledQty)))];
    }

    /// <summary>
    /// Saves a new return with the next SR number of the return month (SD-BR-552), takes its lines' stock back at the shipment's
    /// issue cost (SD-BR-555) and makes the Credit Memo of the qty already billed (SD-BR-556, SD-BR-557).
    /// </summary>
    /// <exception cref="DomainException">
    /// SD-E-551, 553, 554; SD-E-231 an original invoice in another currency; the inventory checks of a receipt: MM-E-002 closed month,
    /// MM-E-355 a lot the item does not have, MM-E-363 a lot for an item without lot management, MM-E-713 Location; Common-E-005;
    /// BC-E-423.
    /// </exception>
    /// <exception cref="BadRequestException">400 BC-E-556 when the original invoices mix VAT included and excluded (BC-BR-556).</exception>
    public async Task<SalesReturnCreatedDto> CreateAsync(SaveSalesReturnRequest request, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var returnDt = request.ReturnDt ?? clock.Today();

        // SD-BR-551: the shipment is locked before its lines' returned and billed qty are read, as invoice saves do
        var shipment = await returns.LockShipmentAsync(request.ShipmentId, companyId, transaction, cancellationToken)
            ?? throw new DomainException(SalesReturnRules.ShipmentCode, request.ShipmentId);
        // BC-BR-603: a draft shipment is not returned until it is confirmed
        DocumentConfirmStatus.EnsureNoDraft([(shipment.ShipNo, shipment.ConfirmStatus)]);
        var shipmentLines = (await returns.FindShipmentLinesAsync(shipment.Id, companyId, transaction, cancellationToken)).ToDictionary(l => l.Id);
        var issues = (await returns.FindShipmentIssuesAsync(shipment.Id, companyId, transaction, cancellationToken)).ToLookup(i => i.RefSeq);
        var context = await ContextAsync(transaction, cancellationToken);
        var lines = SalesReturnRules.Check(
            shipment, null, returnDt,
            [.. (request.Lines ?? []).Select(l => new SalesReturnLineInput(l.ShipmentLineId, l.WarehouseId, l.ReturnQty, l.LotNo))],
            shipmentLines, issues, context.Decimals);
        var credited = await returns.FindCreditedQtyAsync(
            [.. lines.Where(l => l.CreditQty > 0).Select(l => l.ShipmentLineId)], companyId, transaction, cancellationToken);

        var returnNo = await numbers.NextAsync(DocumentNumberFormat.SalesReturn, returnDt, user, transaction, cancellationToken);
        // SD-BR-555: each receipt comes back at the cost it left at; a Kit line brings back its components (MM-BR-007)
        var received = await inventory.PostAsync(
            [.. lines.SelectMany(l => l.Receipts).Select(r => new StockMovementRequest(
                MovementType.Return, returnDt, r.ItemId, r.WarehouseId, r.Qty, r.Prc, returnNo, r.Seq, r.LotId, r.LotNo,
                LocationId: r.LocationId, SetItemId: r.SetItemId))],
            user, transaction, cancellationToken);
        // The line keeps the Location and lot its own item came back to; Location '*' of another warehouse is known once posted
        lines = [.. lines.Select(l => received.FirstOrDefault(m => m.RefSeq == l.Seq && m.ItemId == l.ItemId && m.SetItemId is null) is { } m
            ? l with { LocationId = m.LocationId, LotId = m.LotId ?? l.LotId }
            : l)];
        var reasons = CreditMemoRules.Reasons(request.Reasons);
        var remarks = Clean(request.Remarks);
        var (id, lineIds) = await returns.InsertAsync(
            returnNo, new SalesReturnWrite(shipment.Id, shipment.CustomerId, shipment.BusinessPlaceId, returnDt, reasons, remarks, lines),
            user, companyId, transaction, cancellationToken);

        // SD-BR-556: returned qty grows by the return; the qty left to bill loses the unbilled part (SD-BR-115)
        await returns.AddShipmentLineQtyAsync(
            lines.ToDictionary(l => l.ShipmentLineId, l => (l.ReturnQty, l.UnbilledQty)), user, companyId, transaction, cancellationToken);
        await SetShipmentStatusAsync(shipment.Id, user, transaction, cancellationToken);

        long? memoId = null;
        string? memoNo = null;
        var memo = await CreditMemoAsync(shipment, returnDt, reasons, remarks, lines, credited, context, transaction, cancellationToken);
        if (memo is not null)
        {
            memoNo = await numbers.NextAsync(DocumentNumberFormat.CreditMemo, returnDt, user, transaction, cancellationToken);
            memoId = await returns.InsertCreditMemoAsync(
                memoNo, shipment.BusinessPlaceId, id, memo.Value.Header, memo.Value.Lines, lineIds, user, companyId, transaction, cancellationToken);
        }

        var dto = await ReadAsync(id, transaction, cancellationToken);
        var written = inventory.TakeWritten(transaction).Posted;
        await posting.PublishAllAsync(
            [
                ReturnEvent(PostingEventTypes.GoodsReceiptPosted, dto, dto.ReturnDt, written),
                memoId is { } posted
                    ? await postingDocuments.ReadAsync(PostingEventTypes.SalesInvoicePosted, posted, null, companyId, transaction, cancellationToken)
                    : null,
            ],
            user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new SalesReturnCreatedDto(id, returnNo, memoId, memoNo);
    }

    /// <summary>
    /// SD-BR-559: voids a saved return: its RT receipts are reversed on the void date (today, never before the return, MM-BR-601,
    /// MM-BR-602), its Credit Memo becomes VO and the shipment lines get their returned and unbilled qty back.
    /// </summary>
    /// <exception cref="ConflictException">409 SD-E-559 when the Credit Memo is applied to an invoice.</exception>
    /// <exception cref="DomainException">
    /// SD-E-559 when the return is already void; MM-E-002 when the void date's month is closed; MM-E-001 / 009 / 010 negative stock,
    /// MM-E-356 / 714 a lot or Location balance below zero.
    /// </exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<SalesReturnDto> VoidAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var row = await returns.FindAsync(id, forUpdate: true, companyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        if (row.UpdatedAt != updatedAt)
        {
            throw new ConcurrencyException();
        }
        // The shipment before the Credit Memo, in the order of a save
        await returns.LockShipmentAsync(row.ShipmentId, companyId, transaction, cancellationToken);
        var memo = await returns.FindCreditMemoAsync(id, forUpdate: true, companyId, transaction, cancellationToken);
        if (!SalesReturnRules.CanVoid(row.Status, row.ReturnNo, memo?.TotDnAmt, memo?.BalAmt))
        {
            throw new ConflictException(SalesReturnRules.VoidCode, row.ReturnNo);
        }
        var before = await ReadAsync(id, transaction, cancellationToken);
        var voidDt = PostingEvents.ReversalDt(clock.Today(), row.ReturnDt);
        // posting-events.md: the Credit Memo as stored, before it is voided
        var memoBefore = memo is null
            ? null
            : await postingDocuments.ReadAsync(PostingEventTypes.SalesInvoiceVoided, memo.Id, voidDt, companyId, transaction, cancellationToken);

        var receipts = await returns.FindOpenMovementIdsAsync(row.ReturnNo, companyId, transaction, cancellationToken);
        await inventory.ReverseAsync(receipts, voidDt, user, transaction, cancellationToken);
        if (memo is not null)
        {
            await returns.VoidCreditMemoAsync(memo.Id, user, companyId, transaction, cancellationToken);
        }
        await returns.AddShipmentLineQtyAsync(
            before.Lines.ToDictionary(l => l.ShipmentLineId, l => (-l.ReturnQty, -l.UnbilledQty)), user, companyId, transaction, cancellationToken);
        await SetShipmentStatusAsync(row.ShipmentId, user, transaction, cancellationToken);
        if (!await returns.VoidAsync(id, updatedAt, voidDt, user, companyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }

        var dto = await ReadAsync(id, transaction, cancellationToken);
        var reversals = inventory.TakeWritten(transaction).Reversals;
        await posting.PublishAllAsync(
            [ReturnEvent(PostingEventTypes.GoodsReceiptReversed, before, voidDt, reversals), memoBefore], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    // SD-BR-166: the status counts the qty a return took off the qty left to bill as billed (SD-BR-556)
    private async Task SetShipmentStatusAsync(long shipmentId, string user, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var lines = await returns.FindShipmentLinesAsync(shipmentId, companyId, transaction, cancellationToken);
        var status = ShipmentStatus.FromBilling(lines.Select(l => (l.ShipQty - l.ReturnedUnbilledQty, l.BilledQty)));
        await returns.SetShipmentStatusAsync(shipmentId, status, user, companyId, transaction, cancellationToken);
    }

    // SD-BR-557, SD-BR-231: the invoice lines each Credit qty gives back, then the Credit Memo with their price, tax code, rate and
    // currency. Null when no line has a Credit qty
    private async Task<(CreditMemoSave Header, IReadOnlyList<SalesReturnMemoLine> Lines)?> CreditMemoAsync(
        ReturnShipment shipment, DateOnly returnDt, IReadOnlyList<bool> reasons, string? remarks, IReadOnlyList<SalesReturnLine> lines,
        IReadOnlyDictionary<long, decimal> credited, AmountContext context, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var creditLines = lines.Where(l => l.CreditQty > 0).ToList();
        if (creditLines.Count == 0)
        {
            return null;
        }
        var companyId = companyContext.CompanyId;
        var sources = await returns.FindCreditSourcesAsync(
            [.. creditLines.Select(l => l.ShipmentLineId)], companyId, transaction, cancellationToken);
        var picks = new List<(SalesReturnLine Line, CreditPick Pick)>();
        foreach (var line in creditLines)
        {
            var mine = sources.Where(s => s.ShipmentLineId == line.ShipmentLineId).ToList();
            picks.AddRange(SalesReturnRules.AllocateCredit(line.Seq, mine, credited.GetValueOrDefault(line.ShipmentLineId), line.CreditQty)
                .Select(p => (line, p)));
        }
        var newest = picks.Select(p => p.Pick.Source).OrderByDescending(s => s.DnDt).ThenByDescending(s => s.SalesInvoiceId).First();
        foreach (var (_, pick) in picks)
        {
            CreditMemoRules.EnsureCurrency(newest.CurrencyCode, pick.Source.CurrencyCode);
        }

        if (TaxIncludedRules.Mixed(picks.Select(p => p.Pick.Source.TaxIncluded)))
        {
            throw new BadRequestException(TaxIncludedRules.MixedOriginalsCode);
        }

        // SD-BR-231: the rate of each tax code on the date of the newest invoice that uses it
        var taxCodeDates = picks.GroupBy(p => p.Pick.Source.TaxCodeId).ToDictionary(g => g.Key, g => g.Max(p => p.Pick.Source.DnDt));
        var rates = new Dictionary<long, TaxCodeRate>();
        foreach (var code in await taxes.FindTaxCodesAsync([.. taxCodeDates.Keys], companyId, transaction, cancellationToken))
        {
            rates[code.Id] = await taxRates.GetRateAsync(code, taxCodeDates[code.Id], transaction, cancellationToken);
        }
        var inputs = picks.Select((p, i) => new ShipmentInvoiceInput(
            i + 1, p.Pick.Qty, SalesReturnRules.NetPrice(p.Pick.Source.Prc, p.Pick.Source.DcRate), 0m, p.Pick.Source.TaxCodeId)).ToList();
        var (amounts, totals) = ShipmentInvoice.Calculate(
            inputs, newest.CurrencyCode, newest.ExchangeRate, rates, context.Settings, context.Rounder, newest.TaxIncluded);
        var stored = amounts.Select(CreditMemoRules.Stored).ToList();
        var memoLines = picks.Select((p, i) => new SalesReturnMemoLine(
            new CreditMemoLineSave(
                null, i + 1, p.Line.ItemId, null, CreditMemoRules.Flip(p.Pick.Qty), inputs[i].Prc, stored[i].DnAmt, p.Pick.Source.TaxCodeId,
                stored[i].SupplyAmt, stored[i].TaxAmt),
            p.Line.WarehouseId, p.Line.Seq)).ToList();
        var storedTotals = CreditMemoRules.Stored(totals);
        var header = new CreditMemoSave(
            shipment.CustomerId, returnDt, newest.CurrencyCode, newest.ExchangeRate, newest.WarehouseId, newest.Rep, remarks, reasons,
            storedTotals.SupplyAmt, storedTotals.TaxAmt, storedTotals.TotDnAmt, storedTotals.TotBaseAmt, newest.TaxIncluded);
        return (header, memoLines);
    }

    private async Task<SalesReturnDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var r = await returns.FindAsync(id, forUpdate: false, companyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await returns.FindLinesAsync(id, companyId, transaction, cancellationToken);
        var memo = await returns.FindCreditMemoAsync(id, forUpdate: false, companyId, transaction, cancellationToken);
        return new SalesReturnDto(
            r.Id, r.ReturnNo, r.ShipmentId, r.ShipNo, r.CustomerId, r.CustomerName, r.ReturnDt, r.Status, r.VoidDt, r.Reasons, r.Remarks,
            [.. lines.Select(l => new SalesReturnLineDto(
                l.Id, l.Seq, l.ShipmentLineId, l.ShipSeq, l.ItemId, l.ItemCd, l.ItemName, l.Unit, l.WarehouseId, l.WarehouseCode,
                l.LocationCode, l.LotNo, l.ReturnQty, l.UnbilledQty, l.CreditQty, l.CostPrc))],
            memo is null
                ? null
                : new SalesReturnCreditMemoDto(
                    memo.Id, memo.DnNo, CreditMemoRules.Status(memo.Status, memo.TotDnAmt, memo.BalAmt), CreditMemoRules.Flip(memo.TotDnAmt),
                    CreditMemoRules.Flip(memo.BalAmt)),
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy);
    }

    // posting-events.md: a sales return is a stock receipt at cost (doc_type SR); its Credit Memo writes its own invoice event.
    // Each line is a STOCK line at the cost its movements moved, whose source is the shipment line it takes back (5.1)
    private static PostingEvent ReturnEvent(string eventType, SalesReturnDto dto, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements)
    {
        var received = movements.Where(m => m.MovType == MovementType.Return).ToList();
        return new(eventType, DocumentNumberFormat.SalesReturn.Prefix, dto.SalesReturnId, dto.ReturnNo, eventDt, new PostingPayload(
            dto.CustomerId, null, null, null, null, null, null,
            [.. dto.Lines.Select(l =>
            {
                var cost = PostingLines.StockAmount(received, l.Seq);
                return new PostingLine(l.Seq, l.ItemId, null, l.ReturnQty, l.CostPrc, cost)
                {
                    TxItem = PostingTxItems.Stock,
                    PartnerId = dto.CustomerId,
                    WarehouseId = l.WarehouseId,
                    BaseAmt = cost,
                }.From(new PostingSource(DocumentNumberFormat.Shipment.Prefix, null, null, l.ShipmentLineId));
            })],
            PostingMovement.Of(received)));
    }

    // Company settings for amounts (BC-BR-424, BC-BR-543) and the decimals of quantities (BC-BR-425), as on the Credit Memo;
    // without a company the base currency is USD
    private async Task<AmountContext> ContextAsync(IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(transaction, cancellationToken);
        var decimalSettings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, transaction, cancellationToken);
        var countryDecimals = await localization.FindCountryDecimalsAsync(transaction, cancellationToken);
        var sd = decimalSettings.FirstOrDefault(d => d.Module == DecimalModule.Sd);
        var settings = new ShipmentSettings(
            company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode, company?.TaxCalcMode ?? TaxCalcMode.Document,
            sd is null ? RoundingMode.HalfUp : Rounding.ParseMode(sd.RoundingMode));
        var decimals = new DecimalPolicy(
            company?.CountryCode ?? CountryProfiles.Us,
            decimalSettings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))),
            countryDecimals.Select(d => new CountryDecimal(d.CountryCode, d.Module, d.UnitPriceDecimals)),
            currencies.ToDictionary(c => c.CurrencyCode, c => c.CountryCode));
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        return new AmountContext(settings, rounder, decimals);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record AmountContext(ShipmentSettings Settings, IAmountRounder Rounder, IDecimalPolicy Decimals);
}
