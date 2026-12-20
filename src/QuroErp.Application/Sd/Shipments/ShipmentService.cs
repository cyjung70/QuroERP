using System.Data;
using System.Globalization;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentConfirm;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Sd.SalesInvoices;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Bc.BusinessPlaces;
using QuroErp.Domain.Bc.Items;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Codes;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.Warehouses;
using QuroErp.Domain.Sd.Customers;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Domain.Sd.SalesReturns;
using QuroErp.Domain.Sd.Shipments;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Validation;
using QuroErp.Contracts.Common;
using QuroErp.Validation;
using FieldRules = QuroErp.Validation.DocumentRules;

namespace QuroErp.Application.Sd.Shipments;

/// <summary>
/// Shipments (SD-UC-051): list, find, save, void and the lines a shipment or invoice imports. One save is one transaction: header,
/// lines, number, stock issue, order shipped qty and status and, for SHIP_AND_BILL, the invoice (shipment.md "기본 흐름" 5, 6).
/// Every write locks the header row and checks updatedAt (409). A shipment with sales returns that are not void is not changed or
/// voided (SD-BR-561).
/// </summary>
public sealed class ShipmentService(
    IShipmentRepository shipments,
    ICustomerRepository customers,
    ISalesOrderRepository orders,
    ITaxRepository taxes,
    ITaxRateProvider taxRates,
    ILocalizationRepository localization,
    IBusinessPlaceRepository businessPlaces,
    IWarehouseRepository warehouseMasters,
    ExchangeRateService exchangeRates,
    InventoryService inventory,
    DocumentNumberService numbers,
    ICodeValidator codes,
    IBusinessClock clock,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IPostingEventPublisher posting,
    ISalesInvoicePostingRepository postingDocuments,
    ICodeExistence codeExistence,
    IDocumentConfirmRepository confirmations)
{
    /// <summary>The shipment does not exist. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    public async Task<IReadOnlyList<ShipmentSummaryDto>> SearchAsync(ShipmentSearchQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await shipments.SearchAsync(query, ShipmentRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var amounts = await ListAmountsAsync(rows, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new ShipmentSummaryDto(
            r.Id, r.ShipNo, r.Status, r.BillingFlow, r.ShipDt, r.CustomerId, r.CustomerName, r.CurrencyCode, r.SalesInvoiceNo,
            amounts.GetValueOrDefault(r.Id), r.ConfirmStatus))];
    }

    // The shipment amount is not stored: the supply amount of the kept lines at each shipment's date. A listed document may use a
    // currency or tax code no longer in use, so these lookups take them all
    private async Task<Dictionary<long, decimal>> ListAmountsAsync(
        IReadOnlyList<ShipmentRow> rows, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }
        var lines = (await shipments.FindAmountLinesAsync(
            [.. rows.Select(r => r.Id)], companyContext.CompanyId, transaction, cancellationToken)).ToLookup(l => l.ShipmentId);
        if (lines.Count == 0)
        {
            return [];
        }
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var sd = (await localization.FindDecimalSettingsAsync(companyContext.CompanyId, transaction, cancellationToken)).FirstOrDefault(d => d.Module == DecimalModule.Sd);
        var settings = new ShipmentSettings(
            company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode, company?.TaxCalcMode ?? TaxCalcMode.Document,
            sd is null ? RoundingMode.HalfUp : Rounding.ParseMode(sd.RoundingMode));
        var rounder = new AmountRounder(
            (await localization.FindCurrenciesAsync(transaction, cancellationToken)).Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        var codes = await taxes.FindTaxCodesAsync([.. lines.SelectMany(g => g).Select(l => l.TaxCodeId).Distinct()], companyContext.CompanyId, transaction, cancellationToken);
        // VAT excluded amounts are the supply amounts, so they need no rate (a SALES_TAX code may have none on the date)
        var noRates = codes.ToDictionary(c => c.Id, c => new TaxCodeRate(c.Id, 0m));
        var ratesByDate = new Dictionary<DateOnly, Dictionary<long, TaxCodeRate>>();
        var amounts = new Dictionary<long, decimal>();
        foreach (var row in rows.Where(r => lines.Contains(r.Id)))
        {
            var rates = noRates;
            // Only a VAT included document takes the tax out of the line amount (BC-BR-544)
            if (row.TaxIncluded && !ratesByDate.TryGetValue(row.ShipDt, out rates))
            {
                rates = [];
                foreach (var code in codes)
                {
                    rates[code.Id] = await taxRates.GetRateAsync(code, row.ShipDt, transaction, cancellationToken);
                }
                ratesByDate[row.ShipDt] = rates;
            }
            var (_, totals) = ShipmentInvoice.Calculate(
                [.. lines[row.Id].Select(l => new ShipmentInvoiceInput(l.Seq, l.ShipQty, l.ShipPrc, l.DcRate, l.TaxCodeId))],
                row.CurrencyCode, row.ExchangeRate, rates, settings, rounder, row.TaxIncluded);
            amounts[row.Id] = totals.SupplyAmt;
        }
        return amounts;
    }

    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<ShipmentDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>SD-BR-172: the customer's open SHIP_AND_BILL and SHIP_THEN_BILL orders with their lines left to ship.</summary>
    public Task<IReadOnlyList<OpenSalesOrderDto>> OpenOrderLinesAsync(long customerId, CancellationToken cancellationToken) =>
        OpenOrderLinesAsync(customerId, null, null, cancellationToken);

    /// <summary>
    /// SD-BR-172: open SHIP_AND_BILL and SHIP_THEN_BILL orders with their lines left to ship, of the customer or, for the PDA, the
    /// order with this number (MM-BR-921). With itemId only the order's lines of that scanned item (MM-BR-923).
    /// </summary>
    /// <exception cref="BadRequestException">Common-E-005 without customerId or soNo.</exception>
    /// <exception cref="DomainException">
    /// MM-E-923 for an unknown order, one with nothing left to ship or an item with no line left on it; SD-E-172 for a closed
    /// order; SD-E-174 for a BILL_THEN_SHIP order; Common-E-006 for an order of another customer.
    /// </exception>
    public async Task<IReadOnlyList<OpenSalesOrderDto>> OpenOrderLinesAsync(
        long? customerId, string? soNo, long? itemId, CancellationToken cancellationToken)
    {
        var no = Normalize(soNo);
        if (no is null && customerId is null)
        {
            throw new BadRequestException(ShipmentRules.RequiredCode, nameof(OpenSalesOrderDto.CustomerId));
        }
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        PdaDocumentRow? order = null;
        if (no is not null)
        {
            order = await shipments.FindPdaOrderAsync(no, itemId, companyContext.CompanyId, uow.Transaction, cancellationToken);
            PdaIssueRules.EnsurePdaOrder(
                no, order is not null, order?.Status, order?.BillingFlow, order?.CustomerId, customerId, order?.HasOpenLine == true);
        }
        var rows = await shipments.FindOpenOrderLinesAsync(
            no is null ? customerId : null, no, companyContext.CompanyId, uow.Transaction, cancellationToken);
        if (order is not null && itemId is { } id)
        {
            PdaIssueRules.EnsureItemOnDocument(id, order.ItemCd, rows.Select(r => r.ItemId));
            rows = [.. rows.Where(r => r.ItemId == id)];
        }
        await uow.CommitAsync(cancellationToken);
        return [.. rows.GroupBy(r => r.SalesOrderId).Select(g =>
        {
            var o = g.First();
            return new OpenSalesOrderDto(
                o.SalesOrderId, o.SoNo, o.SoDt, o.CurrencyCode, o.ExchangeRate, o.BillingFlow, o.Rep, o.ShipVia, o.ShipName, o.ShipAddr1,
                o.ShipAddr2, o.ShipCity, o.ShipState, o.ShipZipCode, o.ShipCountry, o.ShipPhone,
                [.. g.Select(l => new OpenSalesOrderLineDto(
                    l.SalesOrderLineId, l.Seq, l.ItemId, l.ItemCd, l.ItemName, l.Unit, l.SoQty, l.ShipQty, l.SoQty - l.ShipQty, l.SoPrc, l.DcCd,
                    l.DcRate, l.TaxCodeId, l.LotManaged, l.LocationManaged))],
                o.CustomerId, o.CustomerName);
        })];
    }

    /// <summary>SD-BR-115: SHIP_THEN_BILL lines of the customer in this currency left to bill.</summary>
    public async Task<IReadOnlyList<UnbilledShipmentLineDto>> UnbilledLinesAsync(
        long customerId, string currencyCode, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await shipments.FindUnbilledLinesAsync(
            customerId, currencyCode.Trim().ToUpperInvariant(), companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return rows;
    }

    /// <summary>SD-BR-175: BILL_THEN_SHIP invoice lines of the customer left to ship.</summary>
    public Task<IReadOnlyList<UnshippedInvoiceLineDto>> UnshippedInvoiceLinesAsync(long customerId, CancellationToken cancellationToken) =>
        UnshippedInvoiceLinesAsync(customerId, null, null, cancellationToken);

    /// <summary>
    /// SD-BR-175: BILL_THEN_SHIP invoice lines left to ship, of the customer or, for the PDA, of the invoice with this number
    /// (MM-BR-921). With itemId only the invoice's lines of that scanned item (MM-BR-923).
    /// </summary>
    /// <exception cref="BadRequestException">Common-E-005 without customerId or dnNo.</exception>
    /// <exception cref="DomainException">
    /// MM-E-923 for an unknown invoice, one with nothing left to ship or an item with no line left on it; SD-E-175 for an invoice
    /// that is void or not BILL_THEN_SHIP; Common-E-006 for an invoice of another customer.
    /// </exception>
    public async Task<IReadOnlyList<UnshippedInvoiceLineDto>> UnshippedInvoiceLinesAsync(
        long? customerId, string? dnNo, long? itemId, CancellationToken cancellationToken)
    {
        var no = Normalize(dnNo);
        if (no is null && customerId is null)
        {
            throw new BadRequestException(ShipmentRules.RequiredCode, nameof(UnshippedInvoiceLineDto.CustomerId));
        }
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        PdaDocumentRow? invoice = null;
        if (no is not null)
        {
            invoice = await shipments.FindPdaInvoiceAsync(no, itemId, companyContext.CompanyId, uow.Transaction, cancellationToken);
            PdaIssueRules.EnsurePdaInvoice(
                no, invoice is not null, invoice?.Status, invoice?.BillingFlow, invoice?.CustomerId, customerId, invoice?.HasOpenLine == true);
        }
        var rows = await shipments.FindUnshippedInvoiceLinesAsync(
            no is null ? customerId : null, no, companyContext.CompanyId, uow.Transaction, cancellationToken);
        if (invoice is not null && itemId is { } id)
        {
            PdaIssueRules.EnsureItemOnDocument(id, invoice.ItemCd, rows.Select(r => r.ItemId));
            rows = [.. rows.Where(r => r.ItemId == id)];
        }
        await uow.CommitAsync(cancellationToken);
        return rows;
    }

    /// <summary>A scanned document number as stored: trimmed and upper case, null when blank.</summary>
    private static string? Normalize(string? number) =>
        string.IsNullOrWhiteSpace(number) ? null : number.Trim().ToUpperInvariant();

    /// <summary>
    /// MM-BR-913: the ACTIVE Pallets of a warehouse a line can ship, by number start or item, at most
    /// <see cref="ShipmentRoutes.MaxListSize"/>.
    /// </summary>
    /// <exception cref="DomainException">Common-E-005 without a warehouse.</exception>
    public async Task<IReadOnlyList<ShipmentPalletDto>> PalletsAsync(ShipmentPalletQuery query, CancellationToken cancellationToken)
    {
        if (query.WarehouseId is not > 0)
        {
            throw new DomainException(ShipmentRules.RequiredCode, "warehouseId");
        }
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await shipments.FindPalletsAsync(
            query with { PalletNo = Clean(query.PalletNo)?.ToUpperInvariant() }, ShipmentRoutes.MaxListSize, companyContext.CompanyId,
            uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return rows;
    }

    /// <summary>
    /// Saves a new shipment with the next SH number (SD-BR-164), issues its stock and, for SHIP_AND_BILL, makes its invoice. With
    /// draft: true it is a draft (BC-BR-601, BC-BR-602, BC-BR-604): only the shipment is written, without stock, order qty, invoice or
    /// posting event, and the required values, remaining qty and credit limit wait for its confirmation.
    /// </summary>
    /// <exception cref="DomainException">
    /// SD-E-004, 031, 035, 114, 161, 162, 170, 174, 175, MM-E-703, MM-E-710; the inventory checks (MM-E-001, 002, 009, 010, 355,
    /// 356); Common-E-002 for a code value not in use; Common-E-005, Common-E-006; BC-E-412, BC-E-423.
    /// </exception>
    /// <exception cref="ConfirmationRequiredException">SD-W-309 until confirmCreditLimit is true (SD-BR-309).</exception>
    /// <exception cref="BadRequestException">400 BC-E-321 when there is no default business place.</exception>
    /// <exception cref="RowErrorsException">400 Validation.Required for an empty ship-to zip code (item 14, BC-BR-683).</exception>
    /// <exception cref="DomainException">BC-E-604 for a line of a draft sales order (BC-BR-603).</exception>
    public async Task<ShipmentDto> CreateAsync(SaveShipmentRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await codeExistence.EnsureValidAsync(FieldRules.ShipmentRules.Set, request, request.Lines, cancellationToken);
        await EnsureCodesAsync(request, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var confirmStatus = DocumentConfirmStatus.OfCreate(request.Draft);
        var draft = DocumentConfirmStatus.IsDraft(confirmStatus);
        var save = await PrepareAsync(request, stored: null, storedLines: [], draft, user, transaction, cancellationToken);
        // BC-BR-321: a new document belongs to the default business place; the screen does not choose it
        var businessPlaceId = await businessPlaces.FindDefaultIdAsync(companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new BadRequestException(BusinessPlaceRules.NotFoundCode);
        var shipNo = await numbers.NextAsync(DocumentNumberFormat.Shipment, save.Header.ShipDt, user, transaction, cancellationToken);
        var (id, lineIds) = await shipments.InsertAsync(
            shipNo, businessPlaceId, save.Header, ShipmentStatus.Open, save.Added, user, companyContext.CompanyId, transaction, cancellationToken,
            confirmStatus);
        if (draft)
        {
            // BC-BR-602: a draft writes no stock, order qty, invoice or posting event
            var drafted = await ReadAsync(id, transaction, cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return drafted;
        }
        await ApplyAsync(id, shipNo, stored: null, businessPlaceId, save, lineIds, user, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        var moved = inventory.TakeWritten(transaction);
        await posting.PublishAllAsync(
            [
                ShipmentPosting.Event(PostingEventTypes.GoodsIssuePosted, dto, dto.ShipDt, moved.Posted),
                await InvoiceEventAsync(PostingEventTypes.SalesInvoicePosted, dto, null, transaction, cancellationToken),
            ], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto with { Warnings = save.Warnings };
    }

    /// <summary>
    /// Changes the warehouse default, ship-to and remarks, adds lines and deletes the lines left out (SD-BR-171). A deleted line takes
    /// back its stock and shipped qty (SD-BR-163, SD-BR-165, SD-BR-177); a SHIP_AND_BILL invoice follows (SD-BR-167).
    /// </summary>
    /// <exception cref="DomainException">SD-E-023, 104, 107, 168, 561 and the checks of <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConfirmationRequiredException">SD-W-309 as on <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConcurrencyException">updatedAt is missing or differs, the shipment is void, or a line id is not one of this shipment.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    /// <exception cref="RowErrorsException">400 as on <see cref="CreateAsync"/>.</exception>
    public async Task<ShipmentDto> UpdateAsync(long id, SaveShipmentRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureCodesAsync(request, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var row = await LockAsync(id, request.UpdatedAt ?? default, transaction, cancellationToken);
        // After the lock: a row of another company is 404 before its values are checked (TASK-CORE-102)
        await codeExistence.EnsureValidAsync(FieldRules.ShipmentRules.Set, request, request.Lines, cancellationToken);
        SalesOrderEntryRules.EnsureSameCustomer(row.CustomerId, request.CustomerId);
        if (DocumentConfirmStatus.IsDraft(row.ConfirmStatus))
        {
            return await UpdateDraftAsync(uow, row, request, user, cancellationToken);
        }
        await EnsureNotReturnedAsync(row, transaction, cancellationToken);
        await EnsureInvoiceOpenAsync(row, transaction, cancellationToken);
        var lines = await shipments.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var before = await ReadAsync(id, transaction, cancellationToken);
        var invoiceBefore = await InvoiceEventAsync(PostingEventTypes.SalesInvoiceVoided, before, null, transaction, cancellationToken);
        var save = await PrepareAsync(request, row, lines, draft: false, user, transaction, cancellationToken);
        ShipmentRules.EnsureNotBilled(row.BillingFlow, row.ShipNo, save.Deleted);
        var lineIds = await shipments.UpdateAsync(
                id, save.Header, [.. save.Deleted.Select(l => l.Id)], save.Added, row.UpdatedAt, user, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new ConcurrencyException();
        await ApplyAsync(id, row.ShipNo, row, businessPlaceId: null, save, lineIds, user, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        // posting-events.md: the shipment and its SHIP_AND_BILL invoice as they were are reversed, then posted as saved
        var moved = inventory.TakeWritten(transaction);
        await posting.PublishAllAsync(
            [
                ShipmentPosting.Event(
                    PostingEventTypes.GoodsIssueReversed, before, PostingEvents.ReversalDt(moved.Reversals, before.ShipDt), moved.Reversals),
                invoiceBefore,
                ShipmentPosting.Event(PostingEventTypes.GoodsIssuePosted, dto, dto.ShipDt, moved.Posted),
                await InvoiceEventAsync(PostingEventTypes.SalesInvoicePosted, dto, null, transaction, cancellationToken),
            ], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto with { Warnings = save.Warnings };
    }

    /// <summary>
    /// SD-BR-169, SD-BR-177: takes back the stock and shipped qty of every line, voids the shipment and recalculates the order
    /// status; a SHIP_AND_BILL invoice is voided too (SD-BR-113).
    /// </summary>
    /// <exception cref="DomainException">SD-E-104, SD-E-168, SD-E-561; the inventory checks of a reversal (MM-E-002, 356).</exception>
    /// <exception cref="ConflictException">409 BC-E-602 for a draft, which moved nothing to take back: it is deleted instead.</exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row, or the shipment is void.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<ShipmentDto> VoidAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var row = await LockAsync(id, updatedAt, transaction, cancellationToken);
        if (DocumentConfirmStatus.IsDraft(row.ConfirmStatus))
        {
            throw new ConflictException(DraftCode, row.ShipNo);
        }
        var lines = (await shipments.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken)).Select(l => l.ToStored()).ToList();
        await EnsureNotReturnedAsync(row, transaction, cancellationToken);
        ShipmentRules.EnsureNotBilled(row.BillingFlow, row.ShipNo, lines);
        await EnsureInvoiceOpenAsync(row, transaction, cancellationToken);
        // Invoices before orders, as a save locks them (SD-BR-177)
        await LockInvoiceLinesAsync(lines.Select(l => l.SalesInvoiceLineId), transaction, cancellationToken);
        var orderLines = await LockOrderLinesAsync(lines.Select(l => l.SalesOrderLineId), transaction, cancellationToken);
        var before = await ReadAsync(id, transaction, cancellationToken);
        var voidDt = PostingEvents.ReversalDt(clock.Today(), row.ShipDt);
        var invoiceBefore = await InvoiceEventAsync(PostingEventTypes.SalesInvoiceVoided, before, voidDt, transaction, cancellationToken);

        await ReverseAsync(row.ShipNo, row, lines, row.ShipDt, user, transaction, cancellationToken);
        await TakeBackQtyAsync(row.BillingFlow, [], lines, orderLines, user, transaction, cancellationToken);
        if (row.BillingFlow == Customer.ShipAndBill && row.SalesInvoiceId is { } invoiceId)
        {
            await shipments.VoidInvoiceAsync(invoiceId, user, companyContext.CompanyId, transaction, cancellationToken);
        }
        if (!await shipments.VoidAsync(id, row.UpdatedAt, user, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var reversals = inventory.TakeWritten(transaction).Reversals;
        await posting.PublishAllAsync(
            [
                ShipmentPosting.Event(PostingEventTypes.GoodsIssueReversed, before, PostingEvents.ReversalDt(reversals, voidDt), reversals),
                invoiceBefore,
            ], user, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Deletes a draft shipment with its lines (document-state.md 2): it moved no stock, order qty or invoice, so nothing is taken
    /// back. A confirmed shipment is voided instead (SD-BR-169).
    /// </summary>
    /// <exception cref="ConflictException">409 BC-E-601 for a confirmed shipment.</exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row, or the shipment is void.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, updatedAt, uow.Transaction, cancellationToken);
        if (!DocumentConfirmStatus.IsDraft(row.ConfirmStatus))
        {
            throw new ConflictException(DocumentConfirmStatus.AlreadyConfirmedCode, row.ShipNo);
        }
        if (!await shipments.DeleteDraftAsync(id, row.UpdatedAt, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await uow.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Confirms a draft shipment (document-state.md 3, BC-BR-605). Its saved values go through every check of a screen save (required
    /// values, remaining qty, ship-to zip code, stock, closed month, credit limit), then one transaction writes its lines again as a new
    /// shipment's, issues the stock, takes the order qty, makes the SHIP_AND_BILL invoice, writes the posting events and sets it CF with
    /// confirmed_at and confirmed_by. The number stays; the lines get new ids. A failed check changes nothing.
    /// </summary>
    /// <exception cref="ConflictException">409 BC-E-601 for a confirmed shipment.</exception>
    /// <exception cref="DomainException">The checks of <see cref="CreateAsync"/>; BC-E-604 for a line of a draft order.</exception>
    /// <exception cref="ConfirmationRequiredException">SD-W-309 until confirmCreditLimit is true (SD-BR-309).</exception>
    /// <exception cref="ConcurrencyException">The version differs from the stored updatedAt, or the shipment is void.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<ShipmentDto> ConfirmAsync(long id, ConfirmShipmentRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        // BC-BR-605: the status comes before the version, so the same request again is 409 BC-E-601 (BC-TS-010)
        var row = await LockedAsync(id, transaction, cancellationToken);
        DocumentConfirmation.EnsureDraft(row.ConfirmStatus, row.ShipNo);
        EnsureVersion(row, request.Version);
        var storedLines = await shipments.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var save = await PrepareConfirmAsync(row, storedLines, request.ConfirmCreditLimit, user, transaction, cancellationToken);
        var businessPlaceId = await confirmations.FindBusinessPlaceIdAsync(
            ConfirmableDocument.Shipment, id, companyContext.CompanyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        // The draft lines moved nothing; they are written again as the new lines of the confirmed shipment
        var lineIds = await shipments.UpdateAsync(
                id, save.Header, [.. storedLines.Select(l => l.Id)], save.Added, row.UpdatedAt, user, companyContext.CompanyId, transaction,
                cancellationToken)
            ?? throw new ConcurrencyException();
        await ApplyAsync(id, row.ShipNo, row, businessPlaceId, save, lineIds, user, transaction, cancellationToken);
        if (!await confirmations.MarkConfirmedAsync(ConfirmableDocument.Shipment, id, user, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var dto = await ReadAsync(id, transaction, cancellationToken);
        // posting-events.md 5: the events are written when the shipment is confirmed
        var moved = inventory.TakeWritten(transaction);
        await posting.PublishAllAsync(
            [
                ShipmentPosting.Event(PostingEventTypes.GoodsIssuePosted, dto, dto.ShipDt, moved.Posted),
                await InvoiceEventAsync(PostingEventTypes.SalesInvoicePosted, dto, null, transaction, cancellationToken),
            ], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto with { Warnings = save.Warnings };
    }

    /// <summary>
    /// Confirms several draft shipments, each in its own transaction (BC-BR-606): one that fails stays a draft and the others are
    /// confirmed. Without confirmWarnings a shipment with a warning to answer stays a draft and returns it.
    /// </summary>
    /// <exception cref="BadRequestException">400 BC-E-605 above 200 items.</exception>
    public Task<ConfirmDocumentsResponse> ConfirmManyAsync(ConfirmDocumentsRequest request, string user, CancellationToken cancellationToken) =>
        DocumentConfirmation.ConfirmManyAsync(
            request, (item, answer) => ConfirmAsync(item.Id, new ConfirmShipmentRequest(item.Version, answer), user, cancellationToken));

    /// <summary>
    /// Takes a confirmed shipment back to a draft (document-state.md 4, BC-BR-607, BC-BR-608): one transaction returns its stock and
    /// Pallets on the shipment's own dates, gives back the order qty (and the shipped qty of BILL_THEN_SHIP invoice lines), voids its
    /// SHIP_AND_BILL invoice and lets go of it, writes the reversal events and sets it DR with confirmed_at and confirmed_by cleared.
    /// The shipment and its lines stay and can be changed again; its confirmation makes a new invoice.
    /// </summary>
    /// <exception cref="ConflictException">409 BC-E-602 for a draft.</exception>
    /// <exception cref="DomainException">
    /// BC-E-603 with the sales invoice that bills it; MM-E-002 when the shipment date's month is closed; SD-E-561 while a sales
    /// return of it is open; SD-E-104 when its SHIP_AND_BILL invoice has a receipt or credit applied; the inventory checks of a reversal.
    /// </exception>
    /// <exception cref="ConcurrencyException">The version differs from the stored updatedAt, or the shipment is void.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<ShipmentDto> UnconfirmAsync(long id, UnconfirmDocumentRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        // BC-BR-608: the status comes before the version, so the same request again is 409 BC-E-602 (BC-TS-010)
        var row = await LockedAsync(id, transaction, cancellationToken);
        DocumentConfirmation.EnsureConfirmed(row.ConfirmStatus, row.ShipNo);
        EnsureVersion(row, request.Version);
        await confirmations.EnsureUnconfirmableAsync(
            ConfirmableDocument.Shipment, id, row.ConfirmStatus, row.ShipNo, row.ShipDt, companyContext.CompanyId, transaction, cancellationToken);
        var lines = (await shipments.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken)).Select(l => l.ToStored()).ToList();
        await EnsureNotReturnedAsync(row, transaction, cancellationToken);
        await EnsureInvoiceOpenAsync(row, transaction, cancellationToken);
        // Invoices before orders, as a save locks them (SD-BR-177)
        await LockInvoiceLinesAsync(lines.Select(l => l.SalesInvoiceLineId), transaction, cancellationToken);
        var orderLines = await LockOrderLinesAsync(lines.Select(l => l.SalesOrderLineId), transaction, cancellationToken);
        var before = await ReadAsync(id, transaction, cancellationToken);
        var invoiceBefore = await InvoiceEventAsync(PostingEventTypes.SalesInvoiceVoided, before, row.ShipDt, transaction, cancellationToken);

        // BC-BR-608: the issues are reversed on their own dates, as an edit deletes lines, so the stock is as if never confirmed
        var reversed = await ReverseOnOriginalDatesAsync(row.ShipNo, row, lines, user, transaction, cancellationToken);
        await inventory.ReverseOnOriginalDatesAsync(reversed, ReversalSide.Increases, user, transaction, cancellationToken);
        await TakeBackQtyAsync(row.BillingFlow, [], lines, orderLines, user, transaction, cancellationToken);
        if (row.BillingFlow == Customer.ShipAndBill && row.SalesInvoiceId is { } invoiceId)
        {
            await shipments.VoidInvoiceAsync(invoiceId, user, companyContext.CompanyId, transaction, cancellationToken);
            await shipments.DetachInvoiceAsync(id, invoiceId, user, companyContext.CompanyId, transaction, cancellationToken);
        }
        if (!await confirmations.MarkDraftAsync(ConfirmableDocument.Shipment, id, user, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var reversals = inventory.TakeWritten(transaction).Reversals;
        await posting.PublishAllAsync(
            [
                ShipmentPosting.Event(PostingEventTypes.GoodsIssueReversed, before, PostingEvents.ReversalDt(reversals, row.ShipDt), reversals),
                invoiceBefore,
            ], user, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    // BC-BR-605: the draft's saved values as a screen would send them for a new shipment, checked as a confirmed save. A tax code the
    // draft left empty takes its default
    private async Task<PreparedSave> PrepareConfirmAsync(
        ShipmentRow row, IReadOnlyList<ShipmentLineRow> lines, bool? confirmCreditLimit, string user, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var s = row.ShipTo;
        var request = new SaveShipmentRequest(
            row.CustomerId, row.ShipDt, row.WarehouseId, row.CurrencyCode, row.ExchangeRate, row.ShipVia, s.ShipName, s.ShipAddr1, s.ShipAddr2,
            s.ShipCity, s.ShipState, s.ShipZipCode, s.ShipCountry, s.ShipPhone, row.Remarks,
            [.. lines.OrderBy(l => l.Seq).Select(l => new SaveShipmentLineRequest(
                null, l.ItemId, l.ItemName, l.WarehouseId, l.ShipQty, l.ShipPrc, l.TaxCodeId > 0 ? l.TaxCodeId : null, l.LotId, l.LotNo,
                l.SalesOrderLineId, l.SalesInvoiceLineId, l.LocationId, l.PalletId))],
            row.UpdatedAt, confirmCreditLimit);
        await codeExistence.EnsureValidAsync(FieldRules.ShipmentRules.Set, request, request.Lines, cancellationToken);
        await EnsureCodesAsync(request, cancellationToken);
        return await PrepareAsync(request, row, storedLines: [], draft: false, user, transaction, cancellationToken);
    }

    /// <summary>BC-E-602: the shipment is a draft, so it has nothing to void or take back (document-state.md 5). Arg: ship_no.</summary>
    public const string DraftCode = DocumentConfirmStatus.DraftCode;

    // BC-BR-602, BC-BR-604: a draft takes its changes with the draft checks and writes only itself
    private async Task<ShipmentDto> UpdateDraftAsync(
        IUnitOfWork uow, ShipmentRow row, SaveShipmentRequest request, string user, CancellationToken cancellationToken)
    {
        var transaction = uow.Transaction;
        var lines = await shipments.FindLinesAsync(row.Id, companyContext.CompanyId, transaction, cancellationToken);
        var save = await PrepareAsync(request, row, lines, draft: true, user, transaction, cancellationToken);
        _ = await shipments.UpdateAsync(
                row.Id, save.Header, [.. save.Deleted.Select(l => l.Id)], save.Added, row.UpdatedAt, user, companyContext.CompanyId, transaction,
                cancellationToken)
            ?? throw new ConcurrencyException();
        var dto = await ReadAsync(row.Id, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    // posting-events.md: the invoice a SHIP_AND_BILL shipment made, as stored; null for the other flows
    private Task<PostingEvent?> InvoiceEventAsync(
        string eventType, ShipmentDto shipment, DateOnly? eventDt, IDbTransaction transaction, CancellationToken cancellationToken) =>
        shipment.BillingFlow == Customer.ShipAndBill
            ? postingDocuments.ReadAsync(eventType, shipment.SalesInvoiceId, eventDt, companyContext.CompanyId, transaction, cancellationToken)
            : Task.FromResult<PostingEvent?>(null);

    // Code fields the request sends must be code values in use (codes.md)
    private async Task EnsureCodesAsync(SaveShipmentRequest r, CancellationToken cancellationToken)
    {
        await codes.EnsureValidAsync(CodeMajors.ShipmentVia, Clean(r.ShipVia), cancellationToken);
        await codes.EnsureValidAsync(CodeMajors.State, Clean(r.ShipState)?.ToUpperInvariant(), cancellationToken);
    }

    // A void shipment cannot change any more; the screen that still shows it as open is stale
    private async Task<ShipmentRow> LockAsync(
        long id, DateTimeOffset updatedAt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await LockedAsync(id, transaction, cancellationToken);
        EnsureVersion(row, updatedAt);
        return row;
    }

    // The header locked for update, whatever its version; 404 when it is not this company's
    private async Task<ShipmentRow> LockedAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        return await shipments.FindAsync(
            id, forUpdate: true, companyContext.CompanyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
    }

    private static void EnsureVersion(ShipmentRow row, DateTimeOffset updatedAt)
    {
        if (!(row.UpdatedAt == updatedAt && row.Status != ShipmentStatus.Void))
        {
            throw new ConcurrencyException();
        }
    }

    // SD-BR-561: the sales returns of the shipment are voided first; they hold its stock, qty and Credit Memo
    private async Task EnsureNotReturnedAsync(ShipmentRow row, IDbTransaction transaction, CancellationToken cancellationToken) =>
        SalesReturnRules.EnsureNotReturned(
            row.ShipNo, await shipments.HasOpenReturnAsync(row.Id, companyContext.CompanyId, transaction, cancellationToken));

    // SD-BR-104, SD-BR-167: a SHIP_AND_BILL shipment changes only while its invoice has no receipt or credit applied
    private async Task EnsureInvoiceOpenAsync(ShipmentRow row, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (row.BillingFlow != Customer.ShipAndBill || row.SalesInvoiceId is not { } invoiceId)
        {
            return;
        }
        var invoice = await shipments.FindInvoiceAsync(invoiceId, forUpdate: true, companyContext.CompanyId, transaction, cancellationToken);
        if (invoice is not null)
        {
            ShipmentRules.EnsureInvoiceOpen(invoice.DnNo, invoice.TotDnAmt, invoice.BalAmt);
        }
    }

    private async Task<IReadOnlyDictionary<long, ShipmentOrderLine>> LockOrderLinesAsync(
        IEnumerable<long?> salesOrderLineIds, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var ids = salesOrderLineIds.OfType<long>().Distinct().ToList();
        return ids.Count == 0
            ? new Dictionary<long, ShipmentOrderLine>()
            : (await shipments.LockOrderLinesAsync(ids, companyContext.CompanyId, transaction, cancellationToken)).ToDictionary(l => l.Id);
    }

    // Pallets in id order, after the orders and invoices, as every save takes them
    private async Task<IReadOnlyDictionary<long, ShipmentPallet>> LockPalletsAsync(
        IEnumerable<long?> palletIds, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var ids = palletIds.OfType<long>().Distinct().ToList();
        return ids.Count == 0
            ? new Dictionary<long, ShipmentPallet>()
            : (await shipments.LockPalletsAsync(ids, companyContext.CompanyId, transaction, cancellationToken)).ToDictionary(p => p.Id);
    }

    private async Task<IReadOnlyDictionary<long, ShipmentInvoiceLine>> LockInvoiceLinesAsync(
        IEnumerable<long?> salesInvoiceLineIds, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var ids = salesInvoiceLineIds.OfType<long>().Distinct().ToList();
        return ids.Count == 0
            ? new Dictionary<long, ShipmentInvoiceLine>()
            : (await shipments.LockInvoiceLinesAsync(ids, companyContext.CompanyId, transaction, cancellationToken)).ToDictionary(l => l.Id);
    }

    // Applies the defaults (MM-BR-703, SD-BR-170, SD-BR-174), reads and locks the sources, lets the Domain check, and asks the
    // credit limit question (SD-BR-309)
    private async Task<PreparedSave> PrepareAsync(
        SaveShipmentRequest request, ShipmentRow? stored, IReadOnlyList<ShipmentLineRow> storedLines, bool draft, string user,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var customer = await customers.FindAsync(request.CustomerId, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new DomainException(ShipmentRules.NotFoundCode, request.CustomerId);
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        // BC-BR-424: amounts and tax use the SD module rounding mode; HALF_UP when the setting row is missing
        var decimalSettings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, transaction, cancellationToken);
        var sd = decimalSettings.FirstOrDefault(d => d.Module == DecimalModule.Sd);
        var settings = new ShipmentSettings(
            baseCurrency, company?.TaxCalcMode ?? TaxCalcMode.Document, sd is null ? RoundingMode.HalfUp : Rounding.ParseMode(sd.RoundingMode));
        var currencies = await localization.FindCurrenciesAsync(transaction, cancellationToken);
        var rounder = new AmountRounder(currencies.Where(c => c.UseYn).Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        // BC-BR-423, BC-BR-429: the document currency's country decides the unit price decimals
        var decimalPolicy = new DecimalPolicy(
            company?.CountryCode ?? CountryProfiles.Us,
            decimalSettings.Select(d => new DecimalSetting(d.Module, d.QtyDecimals, Rounding.ParseMode(d.RoundingMode))),
            (await localization.FindCountryDecimalsAsync(transaction, cancellationToken)).Select(d => new CountryDecimal(d.CountryCode, d.Module, d.UnitPriceDecimals)),
            currencies.ToDictionary(c => c.CurrencyCode, c => c.CountryCode));

        // SD-BR-171: saved lines come back unchanged with their id; the ones left out are deleted
        var storedById = storedLines.ToDictionary(l => l.Id);
        var kept = new List<StoredShipmentLine>();
        foreach (var line in request.Lines.Where(l => l.Id is not null))
        {
            // A line id of another shipment means the screen is stale
            var saved = (storedById.GetValueOrDefault(line.Id!.Value) ?? throw new ConcurrencyException()).ToStored();
            ShipmentRules.EnsureUnchanged(saved, Input(line, saved.WarehouseId, saved.TaxCodeId) with
            {
                ShipPrc = line.ShipPrc ?? saved.ShipPrc,
                SalesOrderLineId = line.SalesOrderLineId ?? saved.SalesOrderLineId,
                SalesInvoiceLineId = line.SalesInvoiceLineId ?? saved.SalesInvoiceLineId,
            });
            kept.Add(saved);
        }
        var keptIds = kept.Select(l => l.Id).ToHashSet();
        var deleted = storedLines.Where(l => !keptIds.Contains(l.Id)).Select(l => l.ToStored()).ToList();
        var addedRequests = request.Lines.Where(l => l.Id is null).ToList();

        // Invoices first, then orders: a BILL_THEN_SHIP invoice line names the order line it bills (SD-BR-176). Locking them
        // before reading their qty makes two shipments of one line see each other's (SD-BR-162, SD-BR-175)
        var invoiceLines = await LockInvoiceLinesAsync(
            addedRequests.Select(l => l.SalesInvoiceLineId).Concat(deleted.Select(l => l.SalesInvoiceLineId)), transaction, cancellationToken);
        var orderLines = await LockOrderLinesAsync(
            addedRequests.Where(l => l.SalesInvoiceLineId is null).Select(l => l.SalesOrderLineId)
                .Concat(deleted.Select(l => l.SalesOrderLineId))
                .Concat(invoiceLines.Values.Select(l => l.SalesOrderLineId)),
            transaction, cancellationToken);
        var orderSources = addedRequests.Where(l => l.SalesInvoiceLineId is null && l.SalesOrderLineId is not null)
            .Select(l => orderLines.GetValueOrDefault(l.SalesOrderLineId!.Value)).OfType<ShipmentOrderLine>().ToList();
        // BC-BR-603: a draft order is not shipped until it is confirmed
        DocumentConfirmStatus.EnsureNoDraft(orderSources.Select(o => (o.SoNo, o.ConfirmStatus)));
        var invoiceSources = addedRequests.Where(l => l.SalesInvoiceLineId is not null)
            .Select(l => invoiceLines.GetValueOrDefault(l.SalesInvoiceLineId!.Value)).OfType<ShipmentInvoiceLine>().ToList();
        var billingFlow = ShipmentRules.BillingFlowOf(
            stored?.BillingFlow, orderSources, addedRequests.Any(l => l.SalesInvoiceLineId is not null),
            addedRequests.Any(l => l.SalesInvoiceLineId is null && l.SalesOrderLineId is null),
            Clean(customer.Fields.BillingFlow) ?? Customer.ShipAndBill);

        var (currencyCode, exchangeRate) = await CurrencyAsync(
            request, stored, customer, baseCurrency, orderSources.Select(o => (o.CurrencyCode, o.ExchangeRate))
                .Concat(invoiceSources.Select(i => (i.CurrencyCode, i.ExchangeRate))).ToList(),
            transaction, cancellationToken);
        // SD-BR-170: on a new shipment the currency the request sends must be the order's (or invoice's), not silently replaced by it
        var requestedCurrency = stored is null ? Clean(request.CurrencyCode)?.ToUpperInvariant() : null;
        ShipmentRules.EnsureCurrency(
            requestedCurrency ?? currencyCode, orderSources.Select(o => o.CurrencyCode).Concat(invoiceSources.Select(i => i.CurrencyCode)));
        CheckRate(currencyCode, exchangeRate, settings, rounder);

        // MM-BR-710: only the system issues from the consignment warehouse, so a BILL_THEN_SHIP shipment takes it (SD-BR-176)
        var consignment = await warehouseMasters.FindConsignmentAsync(companyContext.CompanyId, transaction, cancellationToken);
        var warehouseId = billingFlow == Customer.BillThenShip && consignment is not null
            ? consignment.Id
            : request.WarehouseId ?? stored?.WarehouseId
              ?? await shipments.FindDefaultWarehouseAsync(user, companyContext.CompanyId, transaction, cancellationToken)
              ?? throw new DomainException(ShipmentRules.WarehouseCode, 0);
        // MM-BR-913: a Pallet line takes its locked Pallet's warehouse, Location and Lot
        var pallets = await LockPalletsAsync(addedRequests.Select(l => l.PalletId).Concat(deleted.Select(l => l.PalletId)), transaction, cancellationToken);
        // MM-BR-809: a new direct line takes only an item in use (order and invoice lines ship what was already picked)
        var directItemIds = addedRequests.Where(l => l.SalesOrderLineId is null && l.SalesInvoiceLineId is null).Select(l => l.ItemId).Distinct().ToList();
        if (directItemIds.Count > 0)
        {
            Item.EnsureSelectable((await orders.FindItemsByIdAsync(directItemIds, null, companyContext.CompanyId, transaction, cancellationToken))
                .Select(i => (i.ItemCd, i.ValidFlag)));
        }
        // The order of the first order line (an invoice line names its order line), as the lines below give it
        var salesOrderId = stored?.SalesOrderId ?? addedRequests
            .Select(l => l.SalesInvoiceLineId is { } invoiceLineId ? invoiceLines.GetValueOrDefault(invoiceLineId)?.SalesOrderLineId : l.SalesOrderLineId)
            .OfType<long>().Select(id => orderLines.GetValueOrDefault(id)?.SalesOrderId).FirstOrDefault(id => id is not null);
        var shipTo = ShipTo(request);
        if (stored is null && shipTo == EmptyShipTo)
        {
            shipTo = await DefaultShipToAsync(salesOrderId, customer, transaction, cancellationToken);
        }
        var shipDt = stored?.ShipDt ?? request.ShipDt;
        var (directTaxCodes, warnings, certificateNo) = await DirectLineTaxCodesAsync(
            [.. addedRequests.Where(l => l.TaxCodeId is null && l.SalesOrderLineId is null && l.SalesInvoiceLineId is null).Select(l => l.ItemId)
                .Distinct()],
            customer, company?.CountryCode, shipTo.ShipState, shipDt, transaction, cancellationToken);
        var added = ShipmentRules.WithPallets(
            [.. addedRequests.Select(l => Input(
                l, warehouseId, l.TaxCodeId ?? (directTaxCodes.TryGetValue(l.ItemId, out var direct) && l.SalesOrderLineId is null && l.SalesInvoiceLineId is null
                    ? direct
                    : customer.Fields.TaxCodeId ?? 0)))],
            pallets);
        if (billingFlow != Customer.BillThenShip)
        {
            WarehouseRules.EnsureUserSelectable(
                added.Select(l => l.WarehouseId).Concat(warehouseId == stored?.WarehouseId ? [] : [warehouseId]), consignment);
        }

        var itemIds = added.Select(l => l.ItemId).Concat(orderSources.Select(o => o.ItemId)).Concat(invoiceSources.Select(i => i.ItemId)).Distinct().ToList();
        var itemCodes = await shipments.FindItemCodesAsync(itemIds, companyContext.CompanyId, transaction, cancellationToken);
        var usable = await shipments.FindUsableWarehousesAsync(
            [.. added.Select(l => l.WarehouseId).OfType<long>().Append(warehouseId).Distinct()], companyContext.CompanyId, transaction,
            cancellationToken);
        var rates = await TaxRatesAsync(
            added.Select(l => l.TaxCodeId).Concat(kept.Select(l => l.TaxCodeId)).Concat(orderSources.Select(o => o.TaxCodeId))
                .Concat(invoiceSources.Select(i => i.TaxCodeId)),
            shipDt, transaction, cancellationToken);
        var nextSeq = storedLines.Count == 0 ? 1 : storedLines.Max(l => l.Seq) + 1;
        var lines = ShipmentRules.Lines(
            added, nextSeq, billingFlow, request.CustomerId, orderLines, invoiceLines, itemCodes.Keys.ToHashSet(), usable, rates.Keys.ToHashSet(),
            consignment?.Id, currencyCode, decimalPolicy, draft);
        ShipmentRules.EnsurePallets(lines, pallets);
        // BC-BR-604: a draft takes nothing from its orders or invoices, so what is left is checked when it is confirmed
        if (!draft)
        {
            ShipmentRules.EnsureRemaining(lines, deleted, orderLines);
            ShipmentRules.EnsureUnshipped(lines, deleted, invoiceLines, ShipmentStatus.Void);
        }

        // Item 14: a shipment without a ship-to zip code is not saved, so its invoice always has one (validation.md 4). A draft gets
        // it checked when it is confirmed (BC-BR-604)
        if (!draft)
        {
            ThrowIfInvalid(ShipmentRules.CheckHeader(shipTo.ShipZipCode), shipTo.ShipZipCode);
        }
        var header = new ShipmentHeader(
            request.CustomerId, salesOrderId, shipDt, warehouseId, currencyCode, exchangeRate, billingFlow, Clean(request.ShipVia), shipTo,
            Clean(request.Remarks));
        // BC-BR-550: the invoice a shipment makes takes its orders' VAT included flag; a saved shipment keeps its invoice's
        var orderFlags = await shipments.FindOrderTaxIncludedAsync(
            [.. orderSources.Select(o => o.SalesOrderId).Append(header.SalesOrderId ?? 0).Where(id => id > 0).Distinct()],
            companyContext.CompanyId, transaction, cancellationToken);
        var taxIncluded = stored?.TaxIncluded ?? TaxIncludedRules.Default(
            company?.CountryCode ?? CountryProfiles.Us, orderFlags, customer.Fields.TaxIncluded, company?.TaxIncludedDefault ?? false);
        if (!draft)
        {
            AskCreditLimit(request, customer, header, lines, rates, settings, rounder, taxIncluded);
        }
        return new PreparedSave(
            header, lines, kept, deleted, orderLines, invoiceLines, rates, settings, rounder, itemCodes, Clean(customer.Fields.Terms), Clean(customer.Fields.Rep),
            taxIncluded, warnings, certificateNo);
    }

    // BC-BR-542, SD-BR-173: a direct line without a tax code takes the country's exempt code for an item that is not taxable
    // (US taxable = false, KR vat_kind = EXEMPT), else the customer's default tax code, as on a sales order line. BC-BR-525: on a
    // US shipment the ship-to state's valid exemption certificate gives the exempt code; only expired ones keep the customer's
    // code and warn BC-W-525 once for the state. Order lines keep their order line's tax code and never come here
    private async Task<(IReadOnlyDictionary<long, long> TaxCodes, IReadOnlyList<ApiWarning> Warnings, string? CertificateNo)> DirectLineTaxCodesAsync(
        IReadOnlyCollection<long> itemIds, CustomerRow customer, string? countryCode, string? shipState, DateOnly shipDt,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (itemIds.Count == 0)
        {
            return (new Dictionary<long, long>(), [], null);
        }
        var isKr = countryCode == CountryProfiles.Kr;
        var items = await orders.FindItemsByIdAsync(itemIds, null, companyContext.CompanyId, transaction, cancellationToken);
        var exemptCodeId = await orders.FindTaxCodeIdOfKindAsync(
            isKr ? TaxKind.VatExempt : TaxKind.SalesTaxExempt, companyContext.CompanyId, transaction, cancellationToken);
        TaxExemptionDefault? exemption = null;
        if (!isKr && shipState is not null)
        {
            var certificates = await taxes.FindExemptionsAsync(customer.Id, shipState, companyContext.CompanyId, transaction, cancellationToken);
            exemption = TaxExemptionDefault.For(
                certificates.Select(x => new TaxExemptionCertificate(x.CertificateNo, x.StateCode, x.ValidTo)), shipState, shipDt);
        }
        var defaults = items.ToDictionary(
            i => i.Id,
            i => SalesOrderDefaults.TaxCode(customer.Fields.TaxCodeId, exemptCodeId, isKr ? i.VatKind != "EXEMPT" : i.Taxable, exemption));
        IReadOnlyList<ApiWarning> warnings = shipState is not null && defaults.Values.Any(d => d.Warning is not null)
            ? [new ApiWarning(TaxExemptionDefault.ExpiredWarning, [shipState])]
            : [];
        // SD-BR-133: the invoice keeps the certificate a line was exempted by, as an invoice entered directly does
        var certificateNo = exemption is { Exempt: true } && exemptCodeId is { } exempt && defaults.Values.Any(d => d.TaxCodeId == exempt)
            ? exemption.CertificateNo
            : null;
        return (defaults.ToDictionary(d => d.Key, d => d.Value.TaxCodeId ?? 0), warnings, certificateNo);
    }

    // SD-BR-170: a saved shipment keeps its currency; the order or invoice gives it; a direct shipment takes the request's or the
    // customer's currency and the latest rate (BC-BR-412)
    private async Task<(string CurrencyCode, decimal ExchangeRate)> CurrencyAsync(
        SaveShipmentRequest request, ShipmentRow? stored, CustomerRow customer, string baseCurrency,
        List<(string CurrencyCode, decimal ExchangeRate)> sources, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (stored is not null)
        {
            return (stored.CurrencyCode, stored.ExchangeRate);
        }
        if (sources.Count > 0)
        {
            return sources[0];
        }
        var currency = Clean(request.CurrencyCode)?.ToUpperInvariant() ?? Clean(customer.Fields.CurrencyCode) ?? baseCurrency;
        var rate = request.ExchangeRate
            ?? (currency == baseCurrency ? 1m : await exchangeRates.DefaultRateAsync(currency, request.ShipDt, transaction, cancellationToken))
            ?? throw new DomainException(SalesOrderEntryRules.CurrencyCode, currency, "0");
        return (currency, rate);
    }

    // BC-BR-412: a known currency, rate above zero and 1 for the base currency
    private static void CheckRate(string currencyCode, decimal exchangeRate, ShipmentSettings settings, AmountRounder rounder)
    {
        rounder.DecimalsOf(currencyCode);
        if (exchangeRate <= 0 || (currencyCode == settings.BaseCurrencyCode && exchangeRate != 1m))
        {
            throw new DomainException(SalesOrderEntryRules.CurrencyCode, currencyCode, exchangeRate.ToString(CultureInfo.InvariantCulture));
        }
        ExchangeRate.EnsureDecimals(exchangeRate, "exchangeRate");
    }

    private async Task<IReadOnlyDictionary<long, TaxCodeRate>> TaxRatesAsync(
        IEnumerable<long> taxCodeIds, DateOnly date, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var rates = new Dictionary<long, TaxCodeRate>();
        foreach (var code in (await taxes.FindTaxCodesAsync([.. taxCodeIds.Where(id => id > 0).Distinct()], companyContext.CompanyId, transaction, cancellationToken)).Where(c => c.UseYn))
        {
            rates[code.Id] = await taxRates.GetRateAsync(code, date, transaction, cancellationToken);
        }
        return rates;
    }

    // SD-BR-309: the customer's balance plus what this shipment bills goes over the credit limit. A BILL_THEN_SHIP shipment was
    // billed by its invoice, so it adds nothing
    private static void AskCreditLimit(
        SaveShipmentRequest request, CustomerRow customer, ShipmentHeader header, IReadOnlyList<ShipmentLine> lines,
        IReadOnlyDictionary<long, TaxCodeRate> rates, ShipmentSettings settings, IAmountRounder rounder, bool taxIncluded)
    {
        if (request.ConfirmCreditLimit is not null || lines.Count == 0 || header.BillingFlow == Customer.BillThenShip
            || customer.Fields.CreditLimit is not > 0)
        {
            return;
        }
        var (_, totals) = ShipmentInvoice.Calculate(
            [.. lines.Select(l => new ShipmentInvoiceInput(l.Seq, l.ShipQty, l.ShipPrc, l.DcRate, l.TaxCodeId))], header.CurrencyCode,
            header.ExchangeRate, rates, settings, rounder, taxIncluded);
        if (SalesOrderEntryRules.CreditLimitExceeded(customer.Fields.CreditLimit, customer.BalAmt, totals.TotBaseAmt, 0m))
        {
            throw new ConfirmationRequiredException(
                SalesOrderEntryRules.CreditLimitWarningCode, SalesOrderEntryRules.ConfirmCreditLimitField, customer.Fields.CreditLimit!.Value,
                customer.BalAmt + totals.TotBaseAmt);
        }
    }

    // The side effects of a save in the shipment's transaction: stock (SD-BR-163, SD-BR-176, MM-BR-601), lots (MM-BR-355), order
    // and invoice qty and order status (SD-BR-165, SD-BR-108, SD-BR-176, SD-BR-177), the SHIP_AND_BILL invoice (SD-BR-167) and the
    // shipment status (SD-BR-166)
    private async Task ApplyAsync(
        long id, string shipNo, ShipmentRow? stored, long? businessPlaceId, PreparedSave save, IReadOnlyDictionary<int, long> lineIds,
        string user, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var header = save.Header;
        // MM-BR-601: an edit reverses its deleted lines on their own dates, the issues before the new lines are posted and any
        // receipt after them
        var reversed = await ReverseOnOriginalDatesAsync(shipNo, stored, save.Deleted, user, transaction, cancellationToken);
        if (save.Added.Count > 0)
        {
            // Service items have no stock; the inventory service skips them and expands Kits, whose components it assigns in FIFO
            // order (MM-BR-007, SD-BR-518). A Pallet line issues its Pallet's key (MM-BR-913)
            var posted = await inventory.PostAsync(
                [.. save.Added.Select(l => new StockMovementRequest(
                    MovementType.Delivery, header.ShipDt, l.ItemId, l.WarehouseId, -l.ShipQty, null, shipNo, l.Seq, l.LotId, l.LotNo,
                    LocationId: l.LocationId, PalletId: l.PalletId))],
                user, transaction, cancellationToken);
            await EnsureCostAsync(posted, save.ItemCodes, transaction, cancellationToken);
            // The line keeps the key its own item issued; a Kit line's components keep theirs in the movements
            var itemBySeq = save.Added.ToDictionary(l => l.Seq, l => l.ItemId);
            var keys = posted
                .Where(m => m.RefSeq is { } seq && itemBySeq.GetValueOrDefault(seq) == m.ItemId && m.LocationId is not null && m.LotId is not null)
                .GroupBy(m => m.RefSeq!.Value)
                .ToDictionary(g => g.Key, g => (g.First().LocationId!.Value, g.First().LotId!.Value));
            if (keys.Count > 0)
            {
                await shipments.SetLineKeysAsync(id, keys, companyContext.CompanyId, transaction, cancellationToken);
            }
            var shipped = save.Added.Where(l => l.PalletId is not null).Select(l => new ShipmentPalletShip(l.PalletId!.Value, l.Seq, l.ShipQty)).ToList();
            if (shipped.Count > 0)
            {
                await shipments.ShipPalletsAsync(shipped, header.ShipDt, shipNo, user, companyContext.CompanyId, transaction, cancellationToken);
            }
        }
        await inventory.ReverseOnOriginalDatesAsync(reversed, ReversalSide.Increases, user, transaction, cancellationToken);
        await TakeBackQtyAsync(header.BillingFlow, save.Added, save.Deleted, save.OrderLines, user, transaction, cancellationToken);

        var invoiceId = stored?.SalesInvoiceId;
        if (header.BillingFlow == Customer.ShipAndBill)
        {
            invoiceId = await BillAsync(invoiceId, businessPlaceId ?? 0, save, lineIds, user, transaction, cancellationToken);
        }
        var status = ShipmentStatus.FromBilling(
            save.Kept.Select(l => (l.ShipQty, l.BilledQty)).Concat(save.Added.Select(l => (l.ShipQty, l.BilledQty))));
        await shipments.SetStatusAsync(id, status, invoiceId, user, companyContext.CompanyId, transaction, cancellationToken);
    }

    // MM-BR-601: a void is reversed on the day it is made, never before the shipment itself. Service lines have no movement. A
    // Pallet line's Pallet is ACTIVE again where it was, after its stock is back (MM-BR-913, MM-BR-916)
    private async Task ReverseAsync(
        string shipNo, ShipmentRow? stored, List<StoredShipmentLine> lines, DateOnly shipDt, string user, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        if (lines.Count == 0)
        {
            return;
        }
        var today = clock.Today();
        var reversalDt = today < shipDt ? shipDt : today;
        var movementIds = await FindOpenMovementIdsAsync(shipNo, stored, lines, transaction, cancellationToken);
        if (movementIds.Count > 0)
        {
            await inventory.ReverseAsync(movementIds, reversalDt, user, transaction, cancellationToken);
        }
        await ReturnPalletsAsync(shipNo, lines, reversalDt, user, transaction, cancellationToken);
    }

    // MM-BR-601, an edit: the issues of the deleted lines are reversed on their own dates and their Pallets go back on the
    // shipment's date. Returns the movements, for the caller to reverse the receipts among them after the new lines
    private async Task<IReadOnlyList<long>> ReverseOnOriginalDatesAsync(
        string shipNo, ShipmentRow? stored, IReadOnlyList<StoredShipmentLine> lines, string user, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        if (lines.Count == 0)
        {
            return [];
        }
        var movementIds = await FindOpenMovementIdsAsync(shipNo, stored, lines, transaction, cancellationToken);
        await inventory.ReverseOnOriginalDatesAsync(movementIds, ReversalSide.Decreases, user, transaction, cancellationToken);
        await ReturnPalletsAsync(shipNo, lines, stored!.ShipDt, user, transaction, cancellationToken);
        return movementIds;
    }

    private async Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        string shipNo, ShipmentRow? stored, IReadOnlyList<StoredShipmentLine> lines, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        // A migrated shipment's stock was issued under its invoice number (0303)
        string[] refKeys = stored?.SalesInvoiceNo is { } dnNo && stored.Id == stored.SalesInvoiceId ? [shipNo, dnNo] : [shipNo];
        return await shipments.FindOpenMovementIdsAsync(
            refKeys, [.. lines.Select(l => l.Seq)], companyContext.CompanyId, transaction, cancellationToken);
    }

    private async Task ReturnPalletsAsync(
        string shipNo, IReadOnlyList<StoredShipmentLine> lines, DateOnly returnDt, string user, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var returned = lines.Where(l => l.PalletId is not null).Select(l => new ShipmentPalletShip(l.PalletId!.Value, l.Seq, l.ShipQty)).ToList();
        if (returned.Count > 0)
        {
            await shipments.ReturnPalletsAsync(returned, returnDt, shipNo, user, companyContext.CompanyId, transaction, cancellationToken);
        }
    }

    // SD-BR-163, SD-BR-114: no issue at a moving average cost of 0, set components included
    private async Task EnsureCostAsync(
        IReadOnlyList<GoodsMovement> posted, IReadOnlyDictionary<long, string> itemCodes, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var zero = posted.Where(m => m.Qty < 0 && m.Prc == 0).ToList();
        if (zero.Count == 0)
        {
            return;
        }
        var itemId = zero[0].ItemId;
        var code = itemCodes.GetValueOrDefault(itemId)
            ?? (await shipments.FindItemCodesAsync([itemId], companyContext.CompanyId, transaction, cancellationToken)).GetValueOrDefault(itemId)
            ?? itemId.ToString(CultureInfo.InvariantCulture);
        ShipmentRules.EnsureCost(0m, code);
    }

    // Shipped qty of order lines (SD-BR-165, SD-BR-176), billed qty of SHIP_AND_BILL order lines (SD-BR-108), shipped qty of
    // BILL_THEN_SHIP invoice lines (SD-BR-176, SD-BR-177), then the status of the orders touched (SD-BR-012)
    private async Task TakeBackQtyAsync(
        string billingFlow, IReadOnlyList<ShipmentLine> added, IReadOnlyList<StoredShipmentLine> deleted,
        IReadOnlyDictionary<long, ShipmentOrderLine> orderLines, string user, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var changes = added.Select(l => (l.SalesOrderLineId, l.SalesInvoiceLineId, Qty: l.ShipQty))
            .Concat(deleted.Select(l => (l.SalesOrderLineId, l.SalesInvoiceLineId, Qty: -l.ShipQty))).ToList();
        var shipQty = Sum(changes.Where(c => c.SalesOrderLineId is not null).Select(c => (c.SalesOrderLineId!.Value, c.Qty)));
        if (shipQty.Count > 0)
        {
            await shipments.AddOrderShipQtyAsync(shipQty, user, companyContext.CompanyId, transaction, cancellationToken);
        }
        if (billingFlow == Customer.ShipAndBill)
        {
            var dnQty = Sum(changes.Where(c => c.SalesOrderLineId is not null && c.SalesInvoiceLineId is null).Select(c => (c.SalesOrderLineId!.Value, c.Qty)));
            if (dnQty.Count > 0)
            {
                await shipments.AddOrderDnQtyAsync(dnQty, user, companyContext.CompanyId, transaction, cancellationToken);
            }
        }
        var shippedQty = Sum(changes.Where(c => c.SalesInvoiceLineId is not null).Select(c => (c.SalesInvoiceLineId!.Value, c.Qty)));
        if (shippedQty.Count > 0)
        {
            await shipments.AddInvoiceShippedQtyAsync(shippedQty, user, companyContext.CompanyId, transaction, cancellationToken);
        }

        var orderIds = shipQty.Keys.Select(l => orderLines.GetValueOrDefault(l)?.SalesOrderId).OfType<long>().Distinct().ToList();
        if (orderIds.Count == 0)
        {
            return;
        }
        foreach (var order in (await shipments.FindOrderQuantitiesAsync(
            orderIds, companyContext.CompanyId, transaction, cancellationToken)).GroupBy(q => q.SalesOrderId))
        {
            var status = SalesOrderStatus.FromShipments(order.Select(q => (q.SoQty, q.ShipQty)));
            if (status != order.First().Status)
            {
                await shipments.SetOrderStatusAsync(order.Key, status, user, companyContext.CompanyId, transaction, cancellationToken);
            }
        }
    }

    // SD-BR-167: the shipment's invoice, made on the first save and kept in line with the shipment's lines afterwards
    private async Task<long> BillAsync(
        long? invoiceId, long businessPlaceId, PreparedSave save, IReadOnlyDictionary<int, long> lineIds, string user, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var h = save.Header;
        var terms = h.SalesOrderId is { } orderId ? await shipments.FindOrderTermsAsync(
            orderId, companyContext.CompanyId, transaction, cancellationToken) : null;
        var termsCode = terms is null ? save.CustomerTerms : terms.Terms;
        // SD-BR-167: the invoice's sales rep is the order's, else the customer's, so it is never empty (the invoice requires it)
        var rep = Clean(terms?.Rep) ?? save.CustomerRep;
        var invoiceHeader = new ShipmentInvoiceHeader(
            h.CustomerId, h.SalesOrderId, h.ShipDt, terms?.DueDt ?? SalesOrderDefaults.DueDate(termsCode, h.ShipDt), termsCode, rep, h.ShipVia,
            terms?.FreightCharge, h.ShipTo, h.CurrencyCode, h.ExchangeRate, h.WarehouseId, h.Remarks, save.TaxIncluded, save.ExemptionCertNo);
        if (invoiceId is null)
        {
            // BC-BR-321: a shipment's invoice belongs to the shipment's business place
            var dnNo = await numbers.NextAsync(DocumentNumberFormat.SalesInvoice, h.ShipDt, user, transaction, cancellationToken);
            invoiceId = await shipments.InsertInvoiceAsync(
                dnNo, businessPlaceId, invoiceHeader, user, companyContext.CompanyId, transaction, cancellationToken);
        }
        // The invoice keeps the lines of the kept shipment lines and the direct lines the invoice screen added (SD-BR-136); new lines
        // continue its line numbers, and the whole invoice is recalculated so document tax rounding stays right (SD-BR-109)
        var stored = await shipments.FindInvoiceLineInputsAsync(invoiceId.Value, companyContext.CompanyId, transaction, cancellationToken);
        var firstSeq = stored.Count == 0 ? 1 : stored.Max(l => l.Seq) + 1;
        var newLines = save.Added.Select((l, i) => (Line: l, Seq: firstSeq + i)).ToList();
        var inputs = stored.Concat(newLines.Select(n => new ShipmentInvoiceInput(n.Seq, n.Line.ShipQty, n.Line.ShipPrc, n.Line.DcRate, n.Line.TaxCodeId)))
            .OrderBy(l => l.Seq).ToList();
        var rates = save.Rates;
        if (inputs.Any(l => !rates.ContainsKey(l.TaxCodeId)))
        {
            rates = await TaxRatesAsync(inputs.Select(l => l.TaxCodeId).Concat(rates.Keys), h.ShipDt, transaction, cancellationToken);
        }
        var (amounts, totals) = ShipmentInvoice.Calculate(
            inputs, h.CurrencyCode, h.ExchangeRate, rates, save.Settings, save.Rounder, save.TaxIncluded);
        var bySeq = amounts.ToDictionary(a => a.Seq);
        var added = newLines.Select(n =>
        {
            var (l, a) = (n.Line, bySeq[n.Seq]);
            return new ShipmentInvoiceLineWrite(
                n.Seq, l.ItemId, l.ItemName, l.ShipQty, l.ShipPrc, a.DnAmt, l.SalesOrderLineId, l.DcCd, l.DcRate, l.WarehouseId, l.TaxCodeId,
                a.SupplyAmt, a.TaxAmt, lineIds[l.Seq]);
        }).ToList();
        await shipments.UpdateInvoiceAsync(
            invoiceId.Value, invoiceHeader, added, amounts, totals, user, companyContext.CompanyId, transaction, cancellationToken);
        return invoiceId.Value;
    }

    private async Task<ShipmentDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var r = await shipments.FindAsync(
            id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await shipments.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var s = r.ShipTo;
        var invoice = r.BillingFlow == Customer.ShipAndBill && r.SalesInvoiceId is { } invoiceId
            ? await shipments.FindInvoiceAsync(invoiceId, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            : null;
        var components = await ComponentsAsync(r.ShipNo, lines, transaction, cancellationToken);
        var canUnconfirm = r.Status != ShipmentStatus.Void && await confirmations.CanUnconfirmAsync(
            ConfirmableDocument.Shipment, r.Id, r.ConfirmStatus, r.ShipDt, companyContext.CompanyId, transaction, cancellationToken);
        return new ShipmentDto(
            r.Id, r.ShipNo, r.Status, r.BillingFlow, r.CustomerId, r.CustomerName, r.SalesOrderId, r.SoNo, r.ShipDt, r.WarehouseId, r.CurrencyCode,
            r.ExchangeRate, r.ShipVia, s.ShipName, s.ShipAddr1, s.ShipAddr2, s.ShipCity, s.ShipState, s.ShipZipCode, s.ShipCountry, s.ShipPhone,
            r.Remarks, r.SalesInvoiceId, r.SalesInvoiceNo,
            [.. lines.Select(l => new ShipmentLineDto(
                l.Id, l.Seq, l.ItemId, l.ItemCd, l.ItemName, l.Unit, l.WarehouseId, l.WarehouseCode, l.LotId, l.LotNo, l.ShipQty, l.ShipPrc, l.DcCd,
                l.DcRate, l.TaxCodeId, l.BilledQty, l.OnhandQty, l.SalesOrderLineId, l.SoNo, l.SoSeq, l.SalesInvoiceLineId, l.DnNo, l.DnSeq,
                l.RemainingQty, l.LocationId, l.LocationCode, l.PalletId, l.PalletNo, l.ShowComponents, components.GetValueOrDefault(l.Seq)))],
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy,
            invoice is not null && !ShipmentRules.IsInvoiceOpen(invoice.TotDnAmt, invoice.BalAmt), r.TaxIncluded, r.ConfirmStatus, canUnconfirm);
    }

    // SD-BR-517, SD-BR-518: the rows under a Kit or Set line. A Kit line shows the components its save issued with their
    // Locations and Lots, or its BOM when nothing is open any more (a void shipment, a migrated one); a Set line shows its BOM
    // when the item shows its components
    private async Task<Dictionary<int, IReadOnlyList<ShipmentComponentDto>>> ComponentsAsync(
        string shipNo, IReadOnlyList<ShipmentLineRow> lines, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var kits = lines.Where(l => l.ItemType == ItemStock.Kit).ToList();
        var sets = lines.Where(l => l.ItemType == ItemStock.Set && l.ShowComponents).ToList();
        if (kits.Count == 0 && sets.Count == 0)
        {
            return [];
        }
        IReadOnlyList<ShipmentKitComponentRow> kitRows = kits.Count == 0
            ? []
            : await shipments.FindKitComponentsAsync(shipNo, companyContext.CompanyId, transaction, cancellationToken);
        var issued = kitRows.ToLookup(c => c.Seq);
        var bom = (await shipments.FindBomAsync(
            [.. kits.Concat(sets).Select(l => l.ItemId).Distinct()], companyContext.CompanyId, transaction, cancellationToken))
            .ToLookup(b => b.SetItemId);
        var components = new Dictionary<int, IReadOnlyList<ShipmentComponentDto>>();
        foreach (var line in kits.Concat(sets))
        {
            components[line.Seq] = line.ItemType == ItemStock.Kit && issued.Contains(line.Seq)
                ? [.. issued[line.Seq].Select(c => new ShipmentComponentDto(c.ItemId, c.ItemCd, c.ItemName, c.Unit, c.Qty, c.LocationCode, c.LotNo))]
                : [.. bom[line.ItemId].Select(b => new ShipmentComponentDto(b.ItemId, b.ItemCd, b.ItemName, b.Unit, b.ChildQty * line.ShipQty))];
        }
        return components;
    }

    private static Dictionary<long, decimal> Sum(IEnumerable<(long Key, decimal Qty)> changes) =>
        changes.GroupBy(c => c.Key).Select(g => (g.Key, Qty: g.Sum(c => c.Qty))).Where(x => x.Qty != 0).ToDictionary(x => x.Key, x => x.Qty);

    private static readonly ShipmentShipTo EmptyShipTo = new(null, null, null, null, null, null, null, null);

    private static ShipmentShipTo ShipTo(SaveShipmentRequest r) => new(
        Clean(r.ShipName), Clean(r.ShipAddr1), Clean(r.ShipAddr2), Clean(r.ShipCity), Clean(r.ShipState)?.ToUpperInvariant(), Clean(r.ShipZipCode),
        Clean(r.ShipCountry), Clean(r.ShipPhone));

    // Item 14 default for a new shipment whose ship-to is all empty: its order's ship-to, else the customer's (shipment.md)
    private async Task<ShipmentShipTo> DefaultShipToAsync(
        long? salesOrderId, CustomerRow customer, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var order = salesOrderId is { } id
            ? await orders.FindAsync(id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            : null;
        if (order is not null)
        {
            var o = order.ShipTo;
            return new ShipmentShipTo(
                Clean(o.ShipName), Clean(o.ShipAddr1), Clean(o.ShipAddr2), Clean(o.ShipCity), Clean(o.ShipState), Clean(o.ShipZipCode),
                Clean(o.ShipCountry), Clean(o.ShipPhone));
        }
        var c = customer.Fields;
        return new ShipmentShipTo(
            Clean(c.ShipName), Clean(c.ShipAddr1), Clean(c.ShipAddr2), Clean(c.ShipCity), Clean(c.ShipState)?.ToUpperInvariant(),
            Clean(c.ShipZipCode), Clean(c.ShipCountry), Clean(c.ShipPhone));
    }

    // BC-BR-683: every field error at once in "errors"; the problem code and args are those of the first error
    private static void ThrowIfInvalid(ValidationResult errors, string? shipZipCode)
    {
        if (errors.IsValid)
        {
            return;
        }
        var first = errors.Errors[0];
        throw new RowErrorsException(
            first.Code,
            [.. errors.Errors.Select(e => (object)new ShipmentFieldErrorDto(
                e.Row, e.Field, e.Field == FieldRules.ShipmentDocumentRules.ShipZipCodeField ? shipZipCode : null, e.Code, e.Args))],
            [.. first.Args]);
    }

    private static ShipmentLineInput Input(SaveShipmentLineRequest line, long defaultWarehouseId, long defaultTaxCodeId) => new(
        line.Id, line.ItemId, Clean(line.ItemName), line.WarehouseId ?? defaultWarehouseId, line.ShipQty, line.ShipPrc ?? 0m,
        line.TaxCodeId ?? defaultTaxCodeId, line.LotId, Clean(line.LotNo)?.ToUpperInvariant(), line.SalesOrderLineId, line.SalesInvoiceLineId,
        line.LocationId, line.PalletId);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// A checked save: header, new lines, kept and deleted saved lines, the locked source lines, tax rates at the shipment date,
    /// amount settings, item codes, the customer's terms (for an invoice without an order) and the VAT included flag of the
    /// invoice (BC-BR-550).
    /// </summary>
    private sealed record PreparedSave(
        ShipmentHeader Header, IReadOnlyList<ShipmentLine> Added, IReadOnlyList<StoredShipmentLine> Kept, IReadOnlyList<StoredShipmentLine> Deleted,
        IReadOnlyDictionary<long, ShipmentOrderLine> OrderLines, IReadOnlyDictionary<long, ShipmentInvoiceLine> InvoiceLines,
        IReadOnlyDictionary<long, TaxCodeRate> Rates, ShipmentSettings Settings, IAmountRounder Rounder, IReadOnlyDictionary<long, string> ItemCodes,
        string? CustomerTerms, string? CustomerRep, bool TaxIncluded, IReadOnlyList<ApiWarning> Warnings, string? ExemptionCertNo);
}
