using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.SupplierInvoices;
using QuroErp.Contracts.Mm.SupplierInvoices;
using QuroErp.Contracts.Mm.VendorReturns;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.GoodsReceipts;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.SupplierInvoices;
using QuroErp.Domain.Mm.VendorReturns;

namespace QuroErp.Application.Mm.VendorReturns;

/// <summary>
/// Vendor returns (MM-UC-033): list, find, the receipt lines to take, save and void. One save is one transaction: header, lines,
/// number, the VR issues at the receipt cost, the receipt lines' returned and invoiced qty and the Debit Memo with its price
/// variances (MM-BR-785~787). A saved return is never changed, only voided (MM-BR-789).
/// </summary>
public sealed class VendorReturnService(
    IVendorReturnRepository returns,
    ISupplierInvoiceRepository invoices,
    ITaxRepository taxes,
    ITaxRateProvider taxRates,
    ILocalizationRepository localization,
    InventoryService inventory,
    DocumentNumberService numbers,
    IBusinessClock clock,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IPostingEventPublisher posting)
{
    /// <summary>The vendor return does not exist. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    public async Task<IReadOnlyList<VendorReturnSummaryDto>> SearchAsync(VendorReturnSearchQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await returns.SearchAsync(query, VendorReturnRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return rows;
    }

    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<VendorReturnDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>MM-BR-783, MM-BR-786: the receipt's inventory item lines with what is left to return and to invoice.</summary>
    /// <exception cref="DomainException">MM-E-781 when the receipt does not exist.</exception>
    public async Task<IReadOnlyList<ReturnableLineDto>> ReturnableLinesAsync(long goodsReceiptId, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await returns.FindReturnableLinesAsync(goodsReceiptId, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new ReturnableLineDto(
            r.GoodsReceiptLineId, r.GrSeq, r.ItemId, r.ItemCd, r.ItemName, r.Unit, r.WarehouseId, r.WarehouseCode, r.LotNo, r.GrQty,
            r.ReturnedQty, r.GrQty - r.ReturnedQty, r.GrQty - r.ReturnedQty - r.InvoicedQty))];
    }

    /// <summary>
    /// Saves a new return with the next VR number of the return month (MM-BR-782), issues its lines at the receipt cost (MM-BR-785)
    /// and makes the Debit Memo of the qty already invoiced (MM-BR-786, MM-BR-787).
    /// </summary>
    /// <exception cref="DomainException">
    /// MM-E-781, 783, 784; the inventory checks of an issue: MM-E-002 closed month, MM-E-001 / 009 / 010 negative stock
    /// (MM-BR-001, 009, 010), MM-E-355 / 356 lot, MM-E-714 Location; Common-E-005; BC-E-412, BC-E-423.
    /// </exception>
    /// <exception cref="BadRequestException">400 BC-E-556 when the original invoices mix VAT included and excluded (BC-BR-556).</exception>
    public async Task<VendorReturnCreatedDto> CreateAsync(SaveVendorReturnRequest request, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var returnDt = request.ReturnDt ?? clock.Today();

        // MM-BR-781: the receipt is locked before its lines' returned and invoiced qty are read, as supplier invoices do
        var receipt = await returns.LockGoodsReceiptAsync(request.GoodsReceiptId, companyId, transaction, cancellationToken)
            ?? throw new DomainException(VendorReturnRules.ReceiptCode, request.GoodsReceiptId);
        // BC-BR-603: a draft receipt is not returned until it is confirmed
        DocumentConfirmStatus.EnsureNoDraft([(receipt.GrNo, receipt.ConfirmStatus)]);
        var receiptLines = (await returns.FindReceiptLinesAsync(receipt.Id, companyId, transaction, cancellationToken)).ToDictionary(l => l.Id);
        var context = await ContextAsync(transaction, cancellationToken);
        var lines = VendorReturnRules.Check(
            receipt, returnDt,
            [.. (request.Lines ?? []).Select(l => new VendorReturnLineInput(l.GoodsReceiptLineId, l.WarehouseId, l.ReturnQty))],
            receiptLines, context.Decimals);

        var returnNo = await numbers.NextAsync(DocumentNumberFormat.VendorReturn, returnDt, user, transaction, cancellationToken);
        // MM-BR-785: each line leaves its warehouse with the receipt line's lot at the receipt cost; the checks of an issue apply
        var issued = (await inventory.PostAsync(
                [.. lines.Select(l => new StockMovementRequest(
                    MovementType.VendorReturn, returnDt, l.ItemId, l.WarehouseId, -l.ReturnQty, l.CostPrc, returnNo, l.Seq, l.LotId,
                    LocationId: l.LocationId))],
                user, transaction, cancellationToken))
            .ToDictionary(m => m.RefSeq!.Value);
        // The line keeps the Location the stock left: Location '*' of another warehouse is known once its movement is posted
        lines = [.. lines.Select(l => l with { LocationId = issued[l.Seq].LocationId })];
        var (id, lineIds) = await returns.InsertAsync(
            returnNo, new VendorReturnWrite(receipt.Id, receipt.VendorId!.Value, receipt.BusinessPlaceId, returnDt, Clean(request.Remarks), lines),
            user, companyId, transaction, cancellationToken);

        // MM-BR-786: returned qty grows by the return; the Debit qty also takes back invoiced qty (a Debit Memo line is negative)
        await returns.AddReceiptLineQtyAsync(
            lines.ToDictionary(l => l.GoodsReceiptLineId, l => (l.ReturnQty, -l.DebitQty)), user, companyId, transaction, cancellationToken);

        var memo = await DebitMemoAsync(receipt, returnNo, returnDt, Clean(request.Remarks), lines, context, transaction, cancellationToken);
        long? memoId = null;
        string? memoNo = null;
        if (memo is not null)
        {
            memoNo = await numbers.NextAsync(DocumentNumberFormat.SupplierInvoice, returnDt, user, transaction, cancellationToken);
            memoId = await returns.InsertDebitMemoAsync(
                memoNo, receipt.BusinessPlaceId, id, memo, lineIds, user, companyId, transaction, cancellationToken);
            await PostVariancesAsync(memoNo, memo, receiptLines, user, transaction, cancellationToken);
        }

        var dto = await ReadAsync(id, transaction, cancellationToken);
        var written = inventory.TakeWritten(transaction).Posted;
        var memoDto = memoId is { } mid ? await ReadDebitMemoAsync(mid, transaction, cancellationToken) : null;
        await posting.PublishAllAsync(
            [
                ReturnEvent(PostingEventTypes.GoodsIssuePosted, dto, dto.ReturnDt, [.. written.Where(m => m.MovType == MovementType.VendorReturn)]),
                memoDto is null
                    ? null
                    : SupplierInvoicePosting.Event(
                        PostingEventTypes.SupplierInvoicePosted, memoDto, memoDto.InvoiceDt, [.. written.Where(m => m.MovType == MovementType.PriceVariance)]),
            ],
            user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new VendorReturnCreatedDto(id, returnNo, memoId, memoNo);
    }

    /// <summary>
    /// MM-BR-789: voids a saved return: its VR issues are reversed on the void date (today, never before the return, MM-BR-601),
    /// the Debit Memo becomes VO with its price variances reversed, and the receipt lines get their returned and invoiced qty back.
    /// </summary>
    /// <exception cref="ConflictException">409 MM-E-789 when a payment cleared the Debit Memo.</exception>
    /// <exception cref="DomainException">MM-E-789 when the return is already void; MM-E-002 when the void date's month is closed.</exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<VendorReturnDto> VoidAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var row = await returns.FindAsync(id, forUpdate: true, companyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        if (row.UpdatedAt != updatedAt)
        {
            throw new ConcurrencyException();
        }
        // The receipt before the Debit Memo, in the order of a save
        await returns.LockGoodsReceiptAsync(row.GoodsReceiptId, companyId, transaction, cancellationToken);
        var memo = await returns.FindDebitMemoAsync(id, forUpdate: true, companyId, transaction, cancellationToken);
        if (!VendorReturnRules.CanVoid(row.Status, row.ReturnNo, memo?.ClsAmt))
        {
            throw new ConflictException(VendorReturnRules.VoidCode, row.ReturnNo);
        }
        var before = await ReadAsync(id, transaction, cancellationToken);
        var memoBefore = memo is null ? null : await ReadDebitMemoAsync(memo.Id, transaction, cancellationToken);
        var voidDt = PostingEvents.ReversalDt(clock.Today(), row.ReturnDt);

        var issues = await returns.FindOpenMovementIdsAsync(MovementType.VendorReturn, row.ReturnNo, companyId, transaction, cancellationToken);
        await inventory.ReverseAsync(issues, voidDt, user, transaction, cancellationToken);
        if (memo is not null)
        {
            // MM-BR-759: the PV reversal moves out of a closed month by itself
            var variances = await returns.FindOpenMovementIdsAsync(MovementType.PriceVariance, memo.InvoiceNo, companyId, transaction, cancellationToken);
            await inventory.ReverseAsync(variances, voidDt, user, transaction, cancellationToken);
            await returns.VoidDebitMemoAsync(memo.Id, user, companyId, transaction, cancellationToken);
        }
        await returns.AddReceiptLineQtyAsync(
            before.Lines.ToDictionary(l => l.GoodsReceiptLineId, l => (-l.ReturnQty, l.DebitQty)), user, companyId, transaction, cancellationToken);
        if (!await returns.VoidAsync(id, updatedAt, voidDt, user, companyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }

        var dto = await ReadAsync(id, transaction, cancellationToken);
        var reversals = inventory.TakeWritten(transaction).Reversals;
        await posting.PublishAllAsync(
            [
                ReturnEvent(PostingEventTypes.GoodsIssueReversed, before, voidDt, [.. reversals.Where(m => m.MovType == MovementType.VendorReturn)]),
                memoBefore is null
                    ? null
                    : SupplierInvoicePosting.Event(
                        PostingEventTypes.SupplierInvoiceReversed, memoBefore, voidDt, [.. reversals.Where(m => m.MovType == MovementType.PriceVariance)]),
            ],
            user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    // MM-BR-787: the invoice lines each Debit qty gives back, then the memo with their price, tax and rate
    private async Task<DebitMemo?> DebitMemoAsync(
        ReturnGoodsReceipt receipt, string returnNo, DateOnly returnDt, string? remarks, IReadOnlyList<VendorReturnLine> lines,
        AmountContext context, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var debited = lines.Where(l => l.DebitQty > 0).ToList();
        if (debited.Count == 0)
        {
            return null;
        }
        var companyId = companyContext.CompanyId;
        var receiptLineIds = debited.Select(l => l.GoodsReceiptLineId).ToList();
        var sources = await returns.FindDebitSourcesAsync(receiptLineIds, companyId, transaction, cancellationToken);
        // Read after this return's qty was added: invoiced qty already lost this return's Debit qty
        var receiptLines = (await invoices.LockReceiptLinesAsync(receiptLineIds, companyId, transaction, cancellationToken)).ToDictionary(l => l.Id);
        var picks = new List<(int Seq, DebitPick Pick)>();
        foreach (var line in debited)
        {
            var mine = sources.Where(s => s.GoodsReceiptLineId == line.GoodsReceiptLineId).ToList();
            // What earlier Debit Memos gave back = matched on invoices − net invoiced qty (before this return)
            var invoicedBefore = receiptLines[line.GoodsReceiptLineId].InvoicedQty + line.DebitQty;
            var alreadyDebited = mine.Sum(s => s.Qty) - invoicedBefore;
            picks.AddRange(VendorReturnRules.AllocateDebit(line.Seq, mine, alreadyDebited, line.DebitQty).Select(p => (line.Seq, p)));
        }

        if (TaxIncludedRules.Mixed(picks.Select(p => p.Pick.Source.TaxIncluded)))
        {
            throw new BadRequestException(TaxIncludedRules.MixedOriginalsCode);
        }

        // Rate of each tax code on the date of the newest invoice that uses it (MM-BR-787: the source line's rate)
        var taxCodeDates = picks.GroupBy(p => p.Pick.Source.TaxCodeId).ToDictionary(g => g.Key, g => g.Max(p => p.Pick.Source.InvoiceDt));
        var codes = await taxes.FindTaxCodesAsync([.. taxCodeDates.Keys], companyId, transaction, cancellationToken);
        var taxCodes = new Dictionary<long, ReceiptTaxCode>();
        foreach (var code in codes)
        {
            taxCodes[code.Id] = new ReceiptTaxCode(await taxRates.GetRateAsync(code, taxCodeDates[code.Id], transaction, cancellationToken), code.TaxKind);
        }
        var missing = taxCodeDates.Keys.FirstOrDefault(k => !taxCodes.ContainsKey(k));
        if (missing != 0)
        {
            throw new DomainException(SupplierInvoiceRules.NotFoundCode, missing);
        }
        return VendorReturnRules.BuildDebitMemo(
            receipt.VendorId!.Value, returnNo, returnDt, remarks, picks, receiptLines, taxCodes, context.Settings, context.Rounder);
    }

    // MM-BR-758, MM-BR-759: qty 0 at the receipt line's item, warehouse and lot, dated the memo date
    private async Task PostVariancesAsync(
        string memoNo, DebitMemo memo, Dictionary<long, ReturnReceiptLine> receiptLines, string user, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var variances = memo.Lines.Select(l => l.Line).Where(l => l.PvAmt != 0).ToList();
        if (variances.Count == 0)
        {
            return;
        }
        await inventory.PostAsync(
            [.. variances.Select(l =>
            {
                var receipt = receiptLines[l.GoodsReceiptLineId];
                return new StockMovementRequest(
                    MovementType.PriceVariance, memo.Header.InvoiceDt, receipt.ItemId, receipt.WarehouseId, 0m, 0m, memoNo, l.Seq,
                    receipt.LotId, Amount: l.PvAmt);
            })],
            user, transaction, cancellationToken);
    }

    private async Task<VendorReturnDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var r = await returns.FindAsync(id, forUpdate: false, companyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await returns.FindLinesAsync(id, companyId, transaction, cancellationToken);
        var memo = await returns.FindDebitMemoAsync(id, forUpdate: false, companyId, transaction, cancellationToken);
        return new VendorReturnDto(
            r.Id, r.ReturnNo, r.GoodsReceiptId, r.GrNo, r.VendorId, r.VendorName, r.ReturnDt, r.Status, r.VoidDt, r.Remarks,
            [.. lines.Select(l => new VendorReturnLineDto(
                l.Id, l.Seq, l.GoodsReceiptLineId, l.GrSeq, l.ItemId, l.ItemCd, l.ItemName, l.Unit, l.WarehouseId, l.WarehouseCode,
                l.LocationCode, l.LotNo, l.ReturnQty, l.DebitQty, l.CostPrc))],
            memo is null ? null : new VendorReturnDebitMemoDto(memo.Id, memo.InvoiceNo, memo.Status, memo.TotAmt, memo.BalAmt),
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy);
    }

    // The Debit Memo as stored, for its posting event (posting-events.md: amounts as stored)
    private async Task<SupplierInvoiceDto> ReadDebitMemoAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var r = await invoices.FindAsync(id, forUpdate: false, companyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await invoices.FindLinesAsync(id, companyId, transaction, cancellationToken);
        return new SupplierInvoiceDto(
            r.Id, r.InvoiceNo, r.Type, r.Status, r.VendorId, r.VendorName, r.RefNo, r.InvoiceDt, r.DueDt, r.Terms, r.CurrencyCode,
            r.ExchangeRate, r.TaxInvoiceReceived, r.Remarks, r.SupplyAmt, r.TaxAmt, r.TotAmt, r.TotBaseAmt, r.ClsAmt, r.BalAmt,
            r.VendorReturnId,
            [.. lines.Select(l => new SupplierInvoiceLineDto(
                l.Id, l.Seq, l.GoodsReceiptLineId, l.GrNo, l.GrSeq, l.ItemId, l.ItemCd, l.ItemName, l.Unit, l.GrQty, l.GrPrc, l.Qty, l.Prc,
                l.TaxCodeId, l.TaxCode, l.SupplyAmt, l.TaxAmt, l.Deductible, l.PvAmt))],
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy, r.TaxIncluded);
    }

    // posting-events.md: a vendor return is a stock issue at cost (doc_type VR); its Debit Memo writes its own invoice events.
    // Each line is a STOCK line at the cost its movements moved, whose source is the goods receipt line it returns (5.1)
    private static PostingEvent ReturnEvent(string eventType, VendorReturnDto dto, DateOnly eventDt, IReadOnlyList<GoodsMovement> movements) =>
        new(eventType, DocumentNumberFormat.VendorReturn.Prefix, dto.VendorReturnId, dto.ReturnNo, eventDt, new PostingPayload(
            dto.VendorId, null, null, null, null, null, null,
            [.. dto.Lines.Select(l =>
            {
                var cost = PostingLines.StockAmount(movements, l.Seq);
                return new PostingLine(l.Seq, l.ItemId, null, l.ReturnQty, l.CostPrc, cost)
                {
                    TxItem = PostingTxItems.Stock,
                    PartnerId = dto.VendorId,
                    WarehouseId = l.WarehouseId,
                    BaseAmt = cost,
                }.From(new PostingSource(DocumentNumberFormat.GoodsReceipt.Prefix, null, null, l.GoodsReceiptLineId));
            })],
            PostingMovement.Of(movements)));

    // Company settings for amounts (BC-BR-424, BC-BR-543) and the decimals of quantities and unit prices (BC-BR-425), as on the
    // supplier invoice; without a company the base currency is USD
    private async Task<AmountContext> ContextAsync(IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(transaction, cancellationToken);
        var decimalSettings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, transaction, cancellationToken);
        var countryDecimals = await localization.FindCountryDecimalsAsync(transaction, cancellationToken);
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var mm = decimalSettings.FirstOrDefault(d => d.Module == DecimalModule.Mm);
        var settings = new SupplierInvoiceSettings(
            baseCurrency, company?.TaxCalcMode ?? TaxCalcMode.Document, mm is null ? RoundingMode.HalfUp : Rounding.ParseMode(mm.RoundingMode));
        var decimals = new DecimalPolicy(
            company?.CountryCode ?? CountryProfiles.Us,
            decimalSettings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))),
            countryDecimals.Select(d => new CountryDecimal(d.CountryCode, d.Module, d.UnitPriceDecimals)),
            currencies.ToDictionary(c => c.CurrencyCode, c => c.CountryCode));
        var rounder = new AmountRounder(currencies.Where(c => c.UseYn).Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        return new AmountContext(settings, rounder, decimals);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record AmountContext(SupplierInvoiceSettings Settings, IAmountRounder Rounder, IDecimalPolicy Decimals);
}
