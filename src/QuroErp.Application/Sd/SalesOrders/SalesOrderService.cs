using System.Data;
using System.Globalization;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentConfirm;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Contracts.Common;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.Quotations;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Domain.Bc.BusinessPlaces;
using QuroErp.Domain.Bc.Carts;
using QuroErp.Domain.Bc.Items;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Codes;
using QuroErp.Domain.Sd.Customers;
using QuroErp.Domain.Sd.Quotations;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Validation;
using QuroErp.Validation;
using FieldRules = QuroErp.Validation.DocumentRules;

namespace QuroErp.Application.Sd.SalesOrders;

/// <summary>
/// Sales orders (SD-UC-002): list, find, save, delete, line defaults and line files. Every write locks the header row and checks
/// updatedAt (409). Saves ask the ship-to (SD-BR-009), price level (SD-BR-010) and credit limit (SD-BR-309) questions. Lines can
/// be taken from quotation lines (SD-BR-657); every save and delete recomputes the converted quantity of the quotation lines it
/// touches in the same transaction (SD-BR-658). Lines can be taken from the signed-in user's cart (SD-UC-002 basic flow 4); a save
/// deletes the cart lines its new lines came from in the same transaction (SD-BR-011, SD-BR-601).
/// </summary>
public sealed class SalesOrderService(
    ISalesOrderRepository orders,
    ICustomerRepository customers,
    ITaxRepository taxes,
    ITaxRateProvider taxRates,
    ILocalizationRepository localization,
    IBusinessPlaceRepository businessPlaces,
    ExchangeRateService exchangeRates,
    DocumentNumberService numbers,
    ICodeValidator codes,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IQuotationRepository quotations,
    IBusinessClock clock,
    ICodeExistence codeExistence,
    IDocumentConfirmRepository confirmations)
{
    /// <summary>The sales order, customer or item does not exist. Arg: id or code.</summary>
    public const string NotFoundCode = "Common-E-006";

    /// <summary>A required value is missing. Arg: field name.</summary>
    public const string RequiredCode = "Common-E-005";

    public async Task<IReadOnlyList<SalesOrderSummaryDto>> SearchAsync(SalesOrderSearchQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await orders.SearchAsync(query, SalesOrderRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new SalesOrderSummaryDto(r.Id, r.SoNo, r.Status, r.SoDt, r.CustomerId, r.CustomerName, r.CurrencyCode, r.TotSoAmt, r.ConfirmStatus))];
    }

    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<SalesOrderDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Saves a new SO order with the next number of the order date's month (SD-BR-006).</summary>
    /// <exception cref="DomainException">SD-E-001, 002, 004, 006, 031, 035, 404; Common-E-002 for a code value not in use; Common-E-005, Common-E-006; BC-E-412; BC-E-423 for a quantity, price or rate with too many decimals.</exception>
    /// <exception cref="ConfirmationRequiredException">SD-W-009, SD-W-010 or SD-W-309 when that question is not answered yet.</exception>
    /// <exception cref="BadRequestException">400 BC-E-321 when there is no default business place.</exception>
    public Task<SalesOrderDto> CreateAsync(SaveSalesOrderRequest request, string user, CancellationToken cancellationToken) =>
        CreateAsync(request, user, appUserId: null, cancellationToken);

    /// <summary>
    /// Saves a new SO order (see <see cref="CreateAsync(SaveSalesOrderRequest, string, CancellationToken)"/>) and deletes the cart lines
    /// of <paramref name="appUserId"/> its lines came from (SD-BR-011). Without a user no cart line is deleted. With draft: true the
    /// order is a draft (BC-BR-601, BC-BR-604): the required values and the ship-to, price level and credit limit questions wait for
    /// its confirmation; a sales order has no stock or posting event either way.
    /// </summary>
    public async Task<SalesOrderDto> CreateAsync(SaveSalesOrderRequest request, string user, long? appUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await codeExistence.EnsureValidAsync(FieldRules.SalesOrderRules.Set, request, request.Lines, cancellationToken);
        await EnsureCodesAsync(request, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var confirmStatus = DocumentConfirmStatus.OfCreate(request.Draft);
        var write = await PrepareAsync(
            request, stored: null, storedLines: [], DocumentConfirmStatus.IsDraft(confirmStatus), user, uow.Transaction, cancellationToken);
        // BC-BR-321: a new document belongs to the default business place; the screen does not choose it
        var businessPlaceId = await businessPlaces.FindDefaultIdAsync(companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new BadRequestException(BusinessPlaceRules.NotFoundCode);
        var soNo = await numbers.NextAsync(DocumentNumberFormat.SalesOrder, request.SoDt, user, uow.Transaction, cancellationToken);
        var id = await orders.InsertAsync(soNo, businessPlaceId, write, user, companyContext.CompanyId, uow.Transaction, cancellationToken, confirmStatus);
        await quotations.RecalculateConvertedQtyAsync(LinkedIds(write.Lines, []), companyContext.CompanyId, uow.Transaction, cancellationToken);
        await ClearCartAsync(request, appUserId, uow.Transaction, cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Saves an SO order (SD-BR-003). The customer stays (SD-BR-023).</summary>
    /// <exception cref="DomainException">SD-E-003, SD-E-023 and the checks of <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConflictException">409 SD-E-035 when the billing flow changes after a shipment or invoice.</exception>
    /// <exception cref="ConcurrencyException">updatedAt is missing or differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public Task<SalesOrderDto> UpdateAsync(long id, SaveSalesOrderRequest request, string user, CancellationToken cancellationToken) =>
        UpdateAsync(id, request, user, appUserId: null, cancellationToken);

    /// <summary>
    /// Saves an SO order (see <see cref="UpdateAsync(long, SaveSalesOrderRequest, string, CancellationToken)"/>) and deletes the cart
    /// lines of <paramref name="appUserId"/> its new lines came from (SD-BR-011). Without a user no cart line is deleted.
    /// </summary>
    public async Task<SalesOrderDto> UpdateAsync(
        long id, SaveSalesOrderRequest request, string user, long? appUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureCodesAsync(request, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, request.UpdatedAt ?? default, uow.Transaction, cancellationToken);
        // After the lock: a row of another company is 404 before its values are checked (TASK-CORE-102)
        await codeExistence.EnsureValidAsync(FieldRules.SalesOrderRules.Set, request, request.Lines, cancellationToken);
        SalesOrderStatus.EnsureEditable(row.Status, row.SoNo);
        SalesOrderEntryRules.EnsureSameCustomer(row.CustomerId, request.CustomerId);
        var lines = await orders.FindLinesAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken);
        // A line already shipped or invoiced stays: deleting it would break the shipment or invoice line (SD-BR-003)
        var keep = request.Lines.Select(l => l.Id).OfType<long>().ToHashSet();
        if (lines.Any(l => !keep.Contains(l.Id) && (l.ShipQty != 0 || l.DnQty != 0)))
        {
            throw new DomainException(SalesOrderStatus.NotEditableCode, row.SoNo);
        }
        // BC-BR-604: a draft keeps the draft checks until it is confirmed
        var write = await PrepareAsync(request, row, lines, DocumentConfirmStatus.IsDraft(row.ConfirmStatus), user, uow.Transaction, cancellationToken);
        if (SalesOrderEntryRules.BillingFlowLocked(
                row.BillingFlow, write.Header.BillingFlow, await orders.HasShipmentOrInvoiceAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken)))
        {
            throw new ConflictException(SalesOrderEntryRules.BillingFlowCode, write.Header.BillingFlow);
        }
        if (!await orders.UpdateAsync(id, write, row.UpdatedAt, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await quotations.RecalculateConvertedQtyAsync(LinkedIds(write.Lines, lines), companyContext.CompanyId, uow.Transaction, cancellationToken);
        await ClearCartAsync(request, appUserId, uow.Transaction, cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Confirms a draft order (document-state.md 3, BC-BR-605). Its saved values go through every check of a screen save (required
    /// values, decimals, quotation remaining qty, credit limit), then one transaction writes its lines again as a new order's, sets it CF
    /// with confirmed_at and confirmed_by and counts its quotation lines' converted qty (SD-BR-658). A sales order has no stock or
    /// posting event (posting-events.md 5). The ship-to and price level questions of a screen save are not asked: confirming changes no
    /// customer or price level. The number stays; the lines get new ids. A failed check changes nothing.
    /// </summary>
    /// <exception cref="ConflictException">409 BC-E-601 for a confirmed order.</exception>
    /// <exception cref="DomainException">The checks of <see cref="CreateAsync(SaveSalesOrderRequest, string, CancellationToken)"/>.</exception>
    /// <exception cref="ConfirmationRequiredException">SD-W-309 until confirmCreditLimit is true (SD-BR-309).</exception>
    /// <exception cref="ConcurrencyException">The version differs from the stored updatedAt.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<SalesOrderDto> ConfirmAsync(long id, ConfirmSalesOrderRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        // BC-BR-605: the status comes before the version, so the same request again is 409 BC-E-601 (BC-TS-010)
        var row = await LockedAsync(id, uow.Transaction, cancellationToken);
        DocumentConfirmation.EnsureDraft(row.ConfirmStatus, row.SoNo);
        EnsureVersion(row, request.Version);
        var storedLines = await orders.FindLinesAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken);
        // BC-BR-605: the draft's saved values as a screen would send them for a new order, checked as a confirmed save. An empty
        // discount code stays empty instead of taking the customer's; an empty tax code takes its default
        var s = row.ShipTo;
        var confirm = new SaveSalesOrderRequest(
            row.CustomerId, row.SoDt, row.ExpShipDt, row.DueDt, row.CurrencyCode, row.ExchangeRate, row.BillingFlow, row.Rep, row.Terms,
            row.ShipVia, s.FreightCharge, s.ShipName, s.ShipAddr1, s.ShipAddr2, s.ShipCity, s.ShipState, s.ShipZipCode, s.ShipCountry,
            s.ShipPhone, s.ShipFax, row.Remarks,
            [.. storedLines.OrderBy(l => l.Seq).Select(l => new SaveSalesOrderLineRequest(
                null, l.ItemId, l.ItemName, l.SoQty, l.SoPrc, l.DcCd ?? string.Empty, l.TaxCodeId > 0 ? l.TaxCodeId : null, l.QuotationLineId))],
            row.UpdatedAt, UpdateCustomerShipTo: false, UpdatePriceLevel: false, request.ConfirmCreditLimit, row.TaxIncluded);
        await codeExistence.EnsureValidAsync(FieldRules.SalesOrderRules.Set, confirm, confirm.Lines, cancellationToken);
        await EnsureCodesAsync(confirm, cancellationToken);
        var write = await PrepareAsync(confirm, stored: null, storedLines: [], draft: false, user, uow.Transaction, cancellationToken);
        // The draft lines are written again as the new lines of the confirmed order
        if (!await orders.UpdateAsync(id, write, row.UpdatedAt, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        if (!await confirmations.MarkConfirmedAsync(ConfirmableDocument.SalesOrder, id, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        // SD-BR-658: the converted qty counts confirmed orders only, so it is counted once the order is CF
        await quotations.RecalculateConvertedQtyAsync(LinkedIds(write.Lines, storedLines), companyContext.CompanyId, uow.Transaction, cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Confirms several draft orders, each in its own transaction (BC-BR-606): one that fails stays a draft and the others are
    /// confirmed. Without confirmWarnings an order with a warning to answer stays a draft and returns it.
    /// </summary>
    /// <exception cref="BadRequestException">400 BC-E-605 above 200 items.</exception>
    public Task<ConfirmDocumentsResponse> ConfirmManyAsync(ConfirmDocumentsRequest request, string user, CancellationToken cancellationToken) =>
        DocumentConfirmation.ConfirmManyAsync(
            request, (item, answer) => ConfirmAsync(item.Id, new ConfirmSalesOrderRequest(item.Version, answer), user, cancellationToken));

    /// <summary>
    /// Takes a confirmed order back to a draft (document-state.md 4, BC-BR-607, BC-BR-608): one transaction sets it DR with
    /// confirmed_at and confirmed_by cleared and gives its quotation lines' converted qty back (SD-BR-658 counts confirmed orders
    /// only). A sales order has no stock, balance or posting event to reverse (posting-events.md 5). The order and its lines stay and
    /// can be changed again.
    /// </summary>
    /// <exception cref="ConflictException">409 BC-E-602 for a draft.</exception>
    /// <exception cref="DomainException">
    /// BC-E-603 with the shipment (not void, drafts included) or invoice that follows it; MM-E-002 when the order date's inventory
    /// month is closed.
    /// </exception>
    /// <exception cref="ConcurrencyException">The version differs from the stored updatedAt.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<SalesOrderDto> UnconfirmAsync(long id, UnconfirmDocumentRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        // BC-BR-608: the status comes before the version, so the same request again is 409 BC-E-602 (BC-TS-010)
        var row = await LockedAsync(id, uow.Transaction, cancellationToken);
        DocumentConfirmation.EnsureConfirmed(row.ConfirmStatus, row.SoNo);
        EnsureVersion(row, request.Version);
        await confirmations.EnsureUnconfirmableAsync(
            ConfirmableDocument.SalesOrder, id, row.ConfirmStatus, row.SoNo, row.SoDt, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var linked = LinkedIds([], await orders.FindLinesAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken));
        await quotations.LockSourceLinesAsync(linked, companyContext.CompanyId, uow.Transaction, cancellationToken);
        if (!await confirmations.MarkDraftAsync(ConfirmableDocument.SalesOrder, id, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        // SD-BR-658: the converted qty counts confirmed orders only, so the quotation lines get this order's qty back
        await quotations.RecalculateConvertedQtyAsync(linked, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <exception cref="DomainException">SD-E-003 when the order is not SO or has a shipment or invoice.</exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, updatedAt, uow.Transaction, cancellationToken);
        SalesOrderStatus.EnsureEditable(row.Status, row.SoNo);
        if (await orders.HasShipmentOrInvoiceAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new DomainException(SalesOrderStatus.NotEditableCode, row.SoNo);
        }
        // SD-BR-658: the quotation lines the order took get their quantity back
        var linked = LinkedIds([], await orders.FindLinesAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken));
        await quotations.LockSourceLinesAsync(linked, companyContext.CompanyId, uow.Transaction, cancellationToken);
        if (!await orders.DeleteAsync(id, updatedAt, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await quotations.RecalculateConvertedQtyAsync(linked, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// SD-BR-657: lines of OP quotations of the customer in the currency, not expired, with quantity left, in quotation number and
    /// line order. The order line takes the price, discount and tax code as they are.
    /// </summary>
    public async Task<IReadOnlyList<OpenQuotationLineDto>> GetOpenQuotationLinesAsync(
        SalesOrderOpenQuotationLinesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var currency = Clean(query.CurrencyCode)?.ToUpperInvariant() ?? throw new DomainException(RequiredCode, "currencyCode");
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await quotations.FindOpenLinesAsync(query.CustomerId, currency, clock.Today(), companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new OpenQuotationLineDto(
            r.QuotationLineId, r.QuotationId, r.QuotationNo, r.QuotationDt, r.ValidTo, r.Seq, r.ItemId, r.ItemCd, r.ItemName, r.Unit, r.Qty,
            r.ConvertedQty, QuotationConversion.RemainingQty(r.Qty, r.ConvertedQty), r.Prc, r.DcCd, r.DcRate, r.TaxCodeId))];
    }

    /// <summary>
    /// The signed-in user's cart lines as new order lines (SD-UC-002 basic flow 4): only the user's own lines (SD-BR-601), of the cart
    /// number or of every cart number, in cart number and sequence order, with the cart quantity and the customer's price, discount
    /// and tax code (SD-BR-401, SD-BR-405, SD-BR-033, BC-BR-552). Lines whose item is gone or not in use are skipped and stay in the
    /// cart. Nothing changes until the order is saved (SD-BR-011).
    /// </summary>
    /// <exception cref="DomainException">Common-E-002 for a cart number that is not a CART_NO code in use.</exception>
    /// <exception cref="NotFoundException">Common-E-006 for an unknown customer.</exception>
    public async Task<SalesOrderCartLinesResult> GetCartLinesAsync(
        long appUserId, SalesOrderCartLinesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.CartNo is { } no)
        {
            await codes.EnsureValidAsync(CartRules.CartNoMajorCode, no.ToString(CultureInfo.InvariantCulture), cancellationToken);
        }
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var context = await LineContextAsync(query.CustomerId, query.ShipState, query.SoDt, uow.Transaction, cancellationToken);
        var cart = await orders.FindCartItemsAsync(appUserId, query.CartNo, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var items = (await orders.FindItemsByIdAsync(
                [.. cart.Select(c => c.ItemId).OfType<long>().Distinct()], context.PriceLevel, companyContext.CompanyId, uow.Transaction, cancellationToken))
            .ToDictionary(i => i.Id);
        var (lines, skipped) = SalesOrderCart.Pick(cart, appUserId, query.CartNo, items.ToDictionary(i => i.Key, i => i.Value.ValidFlag));
        var priced = await WithVatAsync(
            [.. lines.Select(l => context.Defaults(items[l.ItemId!.Value], l.Qty))], query.TaxIncluded, query.SoDt, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new SalesOrderCartLinesResult(
            [.. lines.Select((l, i) => new SalesOrderCartLineDto(l.Id, l.CartNo, l.Seq, priced[i]))],
            [.. skipped.Select(x => new SalesOrderCartSkipDto(
                x.Item.CartNo, x.Item.Seq, x.Item.ItemId is { } itemId ? items.GetValueOrDefault(itemId)?.ItemCd : null, x.Reason))]);
    }

    /// <summary>The values of a new line for the item (SD-BR-016, 033, 401, 405).</summary>
    /// <exception cref="NotFoundException">Common-E-006 for an unknown customer or item code.</exception>
    /// <exception cref="DomainException">MM-E-809 when the item is not in use.</exception>
    public async Task<SalesOrderLineDefaultsDto> GetLineDefaultsAsync(
        SalesOrderLineDefaultsQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var context = await LineContextAsync(query.CustomerId, query.ShipState, query.SoDt, uow.Transaction, cancellationToken);
        var code = query.ItemCd.Trim().ToUpperInvariant();
        var found = await orders.FindItemsByKeyAsync([code], byBarcode: false, context.PriceLevel, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var item = found.Count > 0 ? found[0] : throw new NotFoundException(NotFoundCode, code);
        if (item.ValidFlag == Item.ValidFlagNo)
        {
            throw new DomainException(Item.NotInUseCode, item.ItemCd);
        }
        var defaults = await WithVatAsync([context.Defaults(item, SalesOrderDefaults.Qty)], query.TaxIncluded, query.SoDt, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return defaults[0];
    }

    /// <summary>The discount codes a line can take, in code order (SD-BR-404).</summary>
    public async Task<IReadOnlyList<SalesOrderDiscountRateDto>> GetDiscountRatesAsync(CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rates = await orders.FindDiscountRatesAsync(companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rates.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => new SalesOrderDiscountRateDto(r.Key, r.Value))];
    }

    /// <summary>
    /// Reads a barcode file (SD-UC-045, SD-BR-022): "barcode,qty" per line, the barcode is the item's upc_code (unique, MM-BR-817).
    /// The other rules are those of the line file (SD-BR-017~021).
    /// </summary>
    /// <exception cref="DomainException">SD-E-017 for a file over 1 MB or 1,000 lines.</exception>
    /// <exception cref="NotFoundException">Common-E-006 for an unknown customer.</exception>
    public Task<SalesOrderLineFileResult> ReadBarcodeFileAsync(
        SalesOrderBarcodeUploadQuery query, string text, long byteLength, CancellationToken cancellationToken) =>
        ReadLineFileAsync(
            new SalesOrderLineFileQuery(query.CustomerId, SalesOrderLineFileKind.Barcode, query.ShipState, query.SoDt, query.TaxIncluded), text, byteLength,
            cancellationToken);

    /// <summary>
    /// Reads a line or barcode file (SD-BR-017~022). All rows become lines with the file quantity and the customer's price, or
    /// none when any row is wrong. Nothing is saved.
    /// </summary>
    /// <exception cref="DomainException">SD-E-017 for a file over 1 MB or 1,000 lines; Common-E-002 for an unknown kind.</exception>
    /// <exception cref="NotFoundException">Common-E-006 for an unknown customer.</exception>
    public async Task<SalesOrderLineFileResult> ReadLineFileAsync(
        SalesOrderLineFileQuery query, string text, long byteLength, CancellationToken cancellationToken)
    {
        var byBarcode = query.Kind switch
        {
            SalesOrderLineFileKind.Item => false,
            SalesOrderLineFileKind.Barcode => true,
            _ => throw new DomainException("Common-E-002", "kind", query.Kind ?? string.Empty),
        };
        var (lines, errors) = await ReadFileAsync(
            query.CustomerId, query.ShipState, query.SoDt, query.TaxIncluded, byBarcode, text, byteLength, cancellationToken);
        return new SalesOrderLineFileResult([.. lines.Select(l => l.Line)], errors);
    }

    /// <summary>
    /// Line upload (SD-UC-044): reads an "item code,qty" file (SD-BR-017, SD-BR-018) for the customer the order has picked
    /// (SD-BR-021). Every row becomes a line candidate with the customer's price (SD-BR-401) and qty × price as its amount
    /// (SD-BR-020), or none does when any row is wrong (SD-BR-019). Nothing is saved (SD-BR-021).
    /// </summary>
    /// <exception cref="DomainException">Common-E-005 without a customer; SD-E-017 for a file over 1 MB or 1,000 lines.</exception>
    /// <exception cref="NotFoundException">Common-E-006 for an unknown customer.</exception>
    public async Task<SalesOrderLineUploadResult> UploadLinesAsync(
        SalesOrderLineUploadQuery query, string text, long byteLength, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        // SD-BR-021: a file is read only for the customer of the order
        var customerId = query.CustomerId ?? throw new DomainException(RequiredCode, "customerId");
        var (lines, errors) = await ReadFileAsync(
            customerId, query.ShipState, query.SoDt, query.TaxIncluded, byBarcode: false, text, byteLength, cancellationToken);
        return new SalesOrderLineUploadResult(
            [.. lines.Select(x => new SalesOrderUploadLineDto(
                x.LineNo, x.Line.ItemId, x.Line.ItemCd, x.Line.ItemName, x.Line.Unit, x.Line.SoQty, x.Line.SoPrc,
                SalesOrderLineFile.Amount(x.Line.SoQty, x.Line.SoPrc), x.Line.StdPrc, x.Line.DcCd, x.Line.DcRate, x.Line.TaxCodeId,
                x.Line.Warning))],
            errors);
    }

    // SD-BR-017~020, SD-BR-022: the file rows with the customer's line defaults, or only the error rows when any row is wrong
    private async Task<(IReadOnlyList<(int LineNo, SalesOrderLineDefaultsDto Line)> Lines, IReadOnlyList<SalesOrderLineFileErrorDto> Errors)> ReadFileAsync(
        long customerId, string? shipState, DateOnly? soDt, bool? taxIncluded, bool byBarcode, string text, long byteLength,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (rows, errors) = SalesOrderLineFile.Parse(text, byteLength);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var context = await LineContextAsync(customerId, shipState, soDt, uow.Transaction, cancellationToken);
        var keys = rows.Select(r => byBarcode ? r.Key : r.Key.ToUpperInvariant()).Distinct().ToList();
        var items = (await orders.FindItemsByKeyAsync(keys, byBarcode, context.PriceLevel, companyContext.CompanyId, uow.Transaction, cancellationToken))
            .GroupBy(i => byBarcode ? i.UpcCode! : i.ItemCd).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var lines = new List<(int LineNo, SalesOrderLineDefaultsDto Line)>(rows.Count);
        var all = errors.ToList();
        foreach (var row in rows)
        {
            if (!items.TryGetValue(byBarcode ? row.Key : row.Key.ToUpperInvariant(), out var item))
            {
                all.Add(new SalesOrderFileError(row.LineNo, row.Key, SalesOrderLineFile.NotFoundReason));
            }
            else if (item.ValidFlag == Item.ValidFlagNo)
            {
                all.Add(new SalesOrderFileError(row.LineNo, row.Key, SalesOrderLineFile.NotInUseReason));
            }
            else
            {
                lines.Add((row.LineNo, context.Defaults(item, row.Qty)));
            }
        }
        var priced = await WithVatAsync([.. lines.Select(l => l.Line)], taxIncluded, soDt, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        // SD-BR-019: one wrong row and nothing is added
        return all.Count > 0
            ? ([], [.. all.OrderBy(e => e.LineNo).Select(e => new SalesOrderLineFileErrorDto(e.LineNo, e.Value, e.Reason))])
            : ([.. lines.Select((l, i) => (l.LineNo, priced[i]))], []);
    }

    // BC-BR-552: price levels and standard prices exclude VAT, so the default price of a taxed line on a VAT included order gets its
    // VAT, rounded to the unit price decimals. BC-BR-549: a US company has no VAT included orders (400 BC-E-549)
    private async Task<IReadOnlyList<SalesOrderLineDefaultsDto>> WithVatAsync(
        IReadOnlyList<SalesOrderLineDefaultsDto> lines, bool? taxIncluded, DateOnly? soDt, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        if (taxIncluded != true)
        {
            return lines;
        }
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var country = company?.CountryCode ?? CountryProfiles.Us;
        if (!TaxIncludedRules.Allowed(country, true))
        {
            throw new BadRequestException(TaxIncludedRules.UsCompanyCode);
        }
        var date = soDt ?? DateOnly.FromDateTime(DateTime.Today);
        var rates = new Dictionary<long, decimal>();
        var ids = lines.Select(l => l.TaxCodeId).OfType<long>().Distinct().ToList();
        foreach (var code in (await taxes.FindTaxCodesAsync(ids, companyContext.CompanyId, transaction, cancellationToken)).Where(x => x.UseYn))
        {
            rates[code.Id] = (await taxRates.GetRateAsync(code, date, transaction, cancellationToken)).Rate;
        }
        var currencies = await localization.FindCurrenciesAsync(transaction, cancellationToken);
        var decimalPolicy = new DecimalPolicy(
            country,
            (await localization.FindDecimalSettingsAsync(companyContext.CompanyId, transaction, cancellationToken))
                .Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))),
            (await localization.FindCountryDecimalsAsync(transaction, cancellationToken)).Select(d => new CountryDecimal(d.CountryCode, d.Module, d.UnitPriceDecimals)),
            currencies.ToDictionary(x => x.CurrencyCode, x => x.CountryCode));
        var decimals = decimalPolicy.UnitPriceDecimalsOf(DecimalModule.Sd, null);
        return [.. lines.Select(l => l.TaxCodeId is { } id && rates.TryGetValue(id, out var rate)
            ? l with { SoPrc = TaxIncludedRules.DefaultPrice(l.SoPrc, rate, true, decimals) }
            : l)];
    }

    // Code fields the request sends must be code values in use (codes.md); the customer's defaults were checked when it was saved
    private async Task EnsureCodesAsync(SaveSalesOrderRequest r, CancellationToken cancellationToken)
    {
        await codes.EnsureValidAsync(CodeMajors.SalesRep, Clean(r.Rep), cancellationToken);
        await codes.EnsureValidAsync(CodeMajors.Terms, Clean(r.Terms), cancellationToken);
        await codes.EnsureValidAsync(CodeMajors.ShipmentVia, Clean(r.ShipVia), cancellationToken);
        await codes.EnsureValidAsync(CodeMajors.FreightCharge, Clean(r.FreightCharge), cancellationToken);
        await codes.EnsureValidAsync(CodeMajors.State, Clean(r.ShipState)?.ToUpperInvariant(), cancellationToken);
    }

    // SD-BR-011: the cart lines the new lines came from go in the same transaction; only the user's own (SD-BR-601)
    private async Task ClearCartAsync(SaveSalesOrderRequest request, long? appUserId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var ids = SalesOrderCart.ItemsToClear(request.Lines.Select(l => (l.Id, l.CartItemId)));
        if (appUserId is { } userId && ids.Count > 0)
        {
            await orders.DeleteCartItemsAsync(userId, ids, companyContext.CompanyId, transaction, cancellationToken);
        }
    }

    private async Task<SalesOrderRow> LockAsync(
        long id, DateTimeOffset updatedAt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await LockedAsync(id, transaction, cancellationToken);
        EnsureVersion(row, updatedAt);
        return row;
    }

    // The header locked for update, whatever its version; 404 when it is not this company's
    private async Task<SalesOrderRow> LockedAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        return await orders.FindAsync(id, forUpdate: true, companyContext.CompanyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
    }

    private static void EnsureVersion(SalesOrderRow row, DateTimeOffset updatedAt)
    {
        if (!(row.UpdatedAt == updatedAt))
        {
            throw new ConcurrencyException();
        }
    }

    // Applies the defaults, reads the masters, lets the Domain check and compute, and asks the save questions
    private async Task<SalesOrderWrite> PrepareAsync(
        SaveSalesOrderRequest request, SalesOrderRow? stored, IReadOnlyList<SalesOrderLineRow> storedLines, bool draft, string user,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var customer = await customers.FindAsync(request.CustomerId, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new DomainException(SalesOrderEntryRules.NotFoundCode, request.CustomerId);
        var c = customer.Fields;
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        // BC-BR-424: amounts and tax use the SD module rounding mode; HALF_UP when the setting row is missing
        var decimalSettings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, transaction, cancellationToken);
        var sd = decimalSettings.FirstOrDefault(d => d.Module == DecimalModule.Sd);
        var settings = new SalesOrderSettings(
            baseCurrency, company?.TaxCalcMode ?? TaxCalcMode.Document, sd is null ? RoundingMode.HalfUp : Rounding.ParseMode(sd.RoundingMode));

        var currency = Clean(request.CurrencyCode)?.ToUpperInvariant() ?? stored?.CurrencyCode ?? Clean(c.CurrencyCode) ?? baseCurrency;
        var rate = request.ExchangeRate
            ?? (stored is not null && stored.CurrencyCode == currency ? stored.ExchangeRate : (decimal?)null)
            ?? (currency == baseCurrency ? 1m : await exchangeRates.DefaultRateAsync(currency, request.SoDt, transaction, cancellationToken))
            ?? throw new DomainException(SalesOrderEntryRules.CurrencyCode, currency, "0");
        var terms = Clean(request.Terms) ?? (stored is null ? Clean(c.Terms) : null);
        var header = new SalesOrderHeader(
            request.CustomerId, request.SoDt, request.ExpShipDt ?? request.SoDt, request.DueDt ?? SalesOrderDefaults.DueDate(terms, request.SoDt),
            currency, rate, Clean(request.BillingFlow) ?? stored?.BillingFlow ?? Clean(c.BillingFlow) ?? Customer.ShipAndBill,
            Clean(request.Rep) ?? (stored is null ? Clean(c.Rep) : null), terms, Clean(request.ShipVia), ShipTo(request, stored is null ? c : null),
            Clean(request.Remarks));

        var context = await LineContextAsync(customer, header.ShipTo.ShipState, request.SoDt, company?.CountryCode, transaction, cancellationToken);
        var items = (await orders.FindItemsByIdAsync([.. request.Lines.Select(l => l.ItemId).Distinct()], context.PriceLevel, companyContext.CompanyId, transaction, cancellationToken))
            .ToDictionary(i => i.Id);
        // MM-BR-809: a new line, or a line whose item changed, takes only an item in use; a saved line keeps its item
        var storedItems = storedLines.ToDictionary(l => l.Id, l => l.ItemId);
        Item.EnsureSelectable(request.Lines
            .Where(l => l.Id is not { } lineId || !storedItems.TryGetValue(lineId, out var kept) || kept != l.ItemId)
            .Select(l => items.GetValueOrDefault(l.ItemId)).OfType<SalesOrderItemRow>().Select(i => (i.ItemCd, i.ValidFlag)));
        // SD-BR-657: a saved line keeps the quotation line it was saved with, a new line takes the request's; the quotation lines are
        // locked so two orders do not take the same remaining quantity
        var storedLinks = storedLines.Where(l => l.QuotationLineId is not null).ToDictionary(l => l.Id, l => l.QuotationLineId!.Value);
        long? LinkOf(SaveSalesOrderLineRequest l) =>
            l.Id is { } lineId ? (storedLinks.TryGetValue(lineId, out var kept) ? kept : null) : l.QuotationLineId;
        var sources = (await quotations.LockSourceLinesAsync(
                [.. request.Lines.Select(LinkOf).OfType<long>().Concat(storedLinks.Values).Distinct()], companyContext.CompanyId, transaction, cancellationToken))
            .ToDictionary(x => x.Id);
        // BC-BR-550: a new order takes the flag of the quotations its lines come from
        var taxIncluded = TaxIncluded(
            request.TaxIncluded, stored, [.. sources.Values.Select(x => (x.QuotationId, x.TaxIncluded)).Distinct().Select(x => x.TaxIncluded)], c, company);
        header = header with { TaxIncluded = taxIncluded };
        var drafts = request.Lines.Select(l =>
        {
            var item = items.GetValueOrDefault(l.ItemId);
            if (LinkOf(l) is { } link && sources.TryGetValue(link, out var source))
            {
                // The quotation line's price, discount and tax code as they are (SD-BR-401 and SD-BR-405 do not apply)
                return new SalesOrderLineInput(
                    l.Id, l.ItemId, Clean(l.ItemName), l.SoQty ?? SalesOrderDefaults.Qty, source.Prc, source.DcCd, source.TaxCodeId, link, source.DcRate);
            }
            var dcCd = l.DcCd is null ? (l.Id is null ? context.DiscountCode : null) : Clean(l.DcCd);
            return new SalesOrderLineInput(
                l.Id, l.ItemId, Clean(l.ItemName), l.SoQty ?? SalesOrderDefaults.Qty,
                l.SoPrc ?? SalesOrderDefaults.UnitPrice(item?.LevelPrc, item?.StdPrc), dcCd,
                l.TaxCodeId ?? (item is null ? context.CustomerTaxCodeId : context.TaxDefault(item).TaxCodeId) ?? 0, LinkOf(l));
        }).ToList();

        var currencies = await localization.FindCurrenciesAsync(transaction, cancellationToken);
        var rates = new Dictionary<long, TaxCodeRate>();
        foreach (var code in (await taxes.FindTaxCodesAsync([.. drafts.Select(l => l.TaxCodeId).Distinct()], companyContext.CompanyId, transaction, cancellationToken)).Where(x => x.UseYn))
        {
            rates[code.Id] = await taxRates.GetRateAsync(code, request.SoDt, transaction, cancellationToken);
        }
        var rounder = new AmountRounder(currencies.Where(x => x.UseYn).Select(x => new Currency(x.CurrencyCode, x.Decimals)));
        // BC-BR-423, BC-BR-429: the document currency's country decides the unit price decimals
        var decimalPolicy = new DecimalPolicy(
            company?.CountryCode ?? CountryProfiles.Us,
            decimalSettings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))),
            (await localization.FindCountryDecimalsAsync(transaction, cancellationToken)).Select(d => new CountryDecimal(d.CountryCode, d.Module, d.UnitPriceDecimals)),
            currencies.ToDictionary(x => x.CurrencyCode, x => x.CountryCode));
        // BC-BR-552: price levels and standard prices exclude VAT, so a defaulted price on a VAT included order gets the line's VAT;
        // a quotation line's price stays as it is (SD-BR-657)
        var lines = drafts.Select((l, i) => request.Lines[i].SoPrc is null && l.QuotationLineId is null && taxIncluded && rates.TryGetValue(l.TaxCodeId, out var rate)
            ? l with
            {
                SoPrc = TaxIncludedRules.DefaultPrice(
                    l.SoPrc, rate.Rate, taxIncluded, decimalPolicy.UnitPriceDecimalsOf(DecimalModule.Sd, header.CurrencyCode)),
            }
            : l).ToList();
        var masters = new SalesOrderMasters(items.ToDictionary(i => i.Key, i => i.Value.ItemType ?? string.Empty), context.DiscountRates, rates);
        var (computed, totals) = SalesOrderEntryRules.Calculate(
            header, lines, storedLines.Count > 0 ? stored?.CurrencyCode : null, masters, settings, rounder, decimalPolicy, draft);
        QuotationConversion.EnsureTakes(Takes(computed, storedLines), sources, header.CustomerId, header.CurrencyCode, clock.Today());

        // BC-BR-604: a draft asks nothing; the questions change the customer or price level and check credit, which wait for its
        // confirmation
        if (!draft)
        {
            await AskAsync(request, customer, header, computed, totals, stored, storedLines, items, baseCurrency, user, transaction, cancellationToken);
        }
        return new SalesOrderWrite(header, totals, computed);
    }

    // SD-BR-009, SD-BR-010, SD-BR-309: an unanswered question → 422 with its confirmField and nothing saved; yes to the first two
    // also updates the customer or the price level in this transaction
    private async Task AskAsync(
        SaveSalesOrderRequest request, CustomerRow customer, SalesOrderHeader header, IReadOnlyList<SalesOrderLine> lines, SalesOrderTotals totals,
        SalesOrderRow? stored, IReadOnlyList<SalesOrderLineRow> storedLines, IReadOnlyDictionary<long, SalesOrderItemRow> items, string baseCurrency,
        string user, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var c = customer.Fields;
        var customerShipTo = new SalesOrderShipTo(
            c.ShipName, c.ShipAddr1, c.ShipAddr2, c.ShipCity, c.ShipState, c.ShipZipCode, c.ShipCountry, c.ShipPhone, c.ShipFax, c.FreightCharge);
        if (request.UpdateCustomerShipTo != false && SalesOrderEntryRules.ShipToDiffers(header.ShipTo, customerShipTo))
        {
            if (request.UpdateCustomerShipTo is null)
            {
                throw new ConfirmationRequiredException(SalesOrderEntryRules.ShipToWarningCode, SalesOrderEntryRules.UpdateCustomerShipToField);
            }
            await orders.UpdateCustomerShipToAsync(customer.Id, header.ShipTo, user, companyContext.CompanyId, transaction, cancellationToken);
        }

        // BC-BR-552: price levels exclude VAT, so a VAT included order's prices are not compared with them
        var priceLevel = Clean(c.PriceLevel);
        if (request.UpdatePriceLevel != false && priceLevel is not null && !header.TaxIncluded)
        {
            var saved = storedLines.ToDictionary(
                l => l.Id,
                l => new SalesOrderLine(
                    l.Id, l.Seq, l.ItemId, l.ItemName, l.SoQty, l.SoPrc, l.DcCd, l.DcRate, l.SoAmt, l.TaxCodeId, l.SupplyAmt, l.TaxAmt, l.QuotationLineId));
            var references = items.Values.Where(i => i.ItemType is not null)
                .ToDictionary(i => i.Id, i => new PriceLevelReference(i.Id, i.ItemCd, i.ItemType!, i.StdPrc, i.LevelPrc));
            var changes = SalesOrderEntryRules.PriceLevelChanges(lines, saved, priceLevel, header.CurrencyCode, baseCurrency, references);
            if (changes.Count > 0)
            {
                if (request.UpdatePriceLevel is null)
                {
                    throw new ConfirmationRequiredException(
                        SalesOrderEntryRules.PriceLevelWarningCode, SalesOrderEntryRules.UpdatePriceLevelField,
                        string.Join(", ", changes.Select(x => x.ItemCd)));
                }
                await orders.UpsertPriceLevelAsync(priceLevel, changes, user, companyContext.CompanyId, transaction, cancellationToken);
            }
        }

        if (request.ConfirmCreditLimit is null
            && SalesOrderEntryRules.CreditLimitExceeded(c.CreditLimit, customer.BalAmt, totals.TotBaseAmt, stored?.TotBaseAmt ?? 0m))
        {
            throw new ConfirmationRequiredException(
                SalesOrderEntryRules.CreditLimitWarningCode, SalesOrderEntryRules.ConfirmCreditLimitField, c.CreditLimit!.Value,
                customer.BalAmt + totals.TotBaseAmt - (stored?.TotBaseAmt ?? 0m));
        }
    }

    // The request's ship-to; a new order whose ship-to is all empty takes the customer's (customer is null on update)
    private static SalesOrderShipTo ShipTo(SaveSalesOrderRequest r, CustomerFields? customer)
    {
        var shipTo = new SalesOrderShipTo(
            Clean(r.ShipName), Clean(r.ShipAddr1), Clean(r.ShipAddr2), Clean(r.ShipCity), Clean(r.ShipState)?.ToUpperInvariant(), Clean(r.ShipZipCode),
            Clean(r.ShipCountry), Clean(r.ShipPhone), Clean(r.ShipFax), Clean(r.FreightCharge));
        if (customer is null)
        {
            return shipTo;
        }
        var empty = shipTo with { FreightCharge = null } == new SalesOrderShipTo(null, null, null, null, null, null, null, null, null, null);
        return empty
            ? new SalesOrderShipTo(
                Clean(customer.ShipName), Clean(customer.ShipAddr1), Clean(customer.ShipAddr2), Clean(customer.ShipCity), Clean(customer.ShipState),
                Clean(customer.ShipZipCode), Clean(customer.ShipCountry), Clean(customer.ShipPhone), Clean(customer.ShipFax),
                shipTo.FreightCharge ?? Clean(customer.FreightCharge))
            : shipTo with { FreightCharge = shipTo.FreightCharge ?? Clean(customer.FreightCharge) };
    }

    private async Task<LineContext> LineContextAsync(
        long customerId, string? shipState, DateOnly? soDt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var customer = await customers.FindAsync(customerId, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, customerId);
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        return await LineContextAsync(
            customer, Clean(shipState)?.ToUpperInvariant() ?? Clean(customer.Fields.ShipState), soDt ?? DateOnly.FromDateTime(DateTime.Today),
            company?.CountryCode, transaction, cancellationToken);
    }

    // What line defaults need from the customer and masters (SD-BR-033, 401, 405, BC-BR-525, BC-BR-542)
    private async Task<LineContext> LineContextAsync(
        CustomerRow customer, string? shipState, DateOnly soDt, string? country, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var c = customer.Fields;
        var discountRates = await orders.FindDiscountRatesAsync(companyContext.CompanyId, transaction, cancellationToken);
        var isKr = country == CountryProfiles.Kr;
        var exemptCodeId = await orders.FindTaxCodeIdOfKindAsync(isKr ? TaxKind.VatExempt : TaxKind.SalesTaxExempt, companyContext.CompanyId, transaction, cancellationToken);
        TaxExemptionDefault? exemption = null;
        if (!isKr && shipState is not null)
        {
            var certificates = await taxes.FindExemptionsAsync(customer.Id, shipState, companyContext.CompanyId, transaction, cancellationToken);
            exemption = TaxExemptionDefault.For(certificates.Select(x => new TaxExemptionCertificate(x.CertificateNo, x.StateCode, x.ValidTo)), shipState, soDt);
        }
        return new LineContext(
            Clean(c.PriceLevel), discountRates, SalesOrderDefaults.DiscountCode(c.DcStatus, discountRates), c.TaxCodeId, exemptCodeId, exemption, isKr);
    }

    private async Task<SalesOrderDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var r = await orders.FindAsync(id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await orders.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var locked = await orders.HasShipmentOrInvoiceAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var canUnconfirm = await confirmations.CanUnconfirmAsync(
            ConfirmableDocument.SalesOrder, r.Id, r.ConfirmStatus, r.SoDt, companyContext.CompanyId, transaction, cancellationToken);
        var s = r.ShipTo;
        return new SalesOrderDto(
            r.Id, r.SoNo, r.Status, r.CustomerId, r.CustomerName, r.SoDt, r.ExpShipDt, r.DueDt, r.CurrencyCode, r.ExchangeRate, r.BillingFlow, locked,
            r.Rep, r.Terms, r.ShipVia, s.FreightCharge, s.ShipName, s.ShipAddr1, s.ShipAddr2, s.ShipCity, s.ShipState, s.ShipZipCode, s.ShipCountry,
            s.ShipPhone, s.ShipFax, r.Remarks, r.DcStatus, r.SupplyAmt, r.TaxAmt, r.TotSoAmt, r.TotBaseAmt,
            [.. lines.Select(l => new SalesOrderLineDto(
                l.Id, l.Seq, l.ItemId, l.ItemCd, l.ItemName, l.SoQty, l.SoPrc, l.SoAmt, l.DcCd, l.DcRate, l.StdPrc, l.TaxCodeId, l.SupplyAmt,
                l.TaxAmt, l.ShipQty, l.DnQty, l.InvNo, l.Unit, l.QuotationLineId))],
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy, r.TaxIncluded, r.ConfirmStatus, canUnconfirm);
    }

    // BC-BR-549, BC-BR-550: the sent flag, else the saved order's, else its quotations' (company default when they differ), else the
    // customer's, else the company default. US is always false
    private static bool TaxIncluded(
        bool? sent, SalesOrderRow? stored, IReadOnlyCollection<bool> quotations, CustomerFields customer, CompanyLocalizationRow? company)
    {
        var country = company?.CountryCode ?? CountryProfiles.Us;
        if (!TaxIncludedRules.Allowed(country, sent == true))
        {
            throw new BadRequestException(TaxIncludedRules.UsCompanyCode);
        }
        return TaxIncludedRules.Resolve(
            sent, stored?.TaxIncluded, () => TaxIncludedRules.Default(country, quotations, customer.TaxIncluded, company?.TaxIncludedDefault ?? false));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // The quotation lines linked before or after the save (SD-BR-658)
    private static long[] LinkedIds(IEnumerable<SalesOrderLine> lines, IEnumerable<SalesOrderLineRow> storedLines) =>
        [.. lines.Select(l => l.QuotationLineId).Concat(storedLines.Select(l => l.QuotationLineId)).OfType<long>().Distinct()];

    // SD-BR-657, SD-BR-658: what this order takes from each quotation line before and after the save
    private static List<QuotationTake> Takes(IReadOnlyList<SalesOrderLine> lines, IReadOnlyList<SalesOrderLineRow> storedLines) =>
        [.. LinkedIds(lines, storedLines).Select(id => new QuotationTake(
            id,
            [.. lines.Where(l => l.QuotationLineId == id).Select(l => l.ItemId).Distinct()],
            storedLines.Where(l => l.QuotationLineId == id).Sum(l => l.SoQty),
            lines.Where(l => l.QuotationLineId == id).Sum(l => l.SoQty)))];

    private sealed record LineContext(
        string? PriceLevel, IReadOnlyDictionary<string, decimal> DiscountRates, string? DiscountCode, long? CustomerTaxCodeId,
        long? ExemptTaxCodeId, TaxExemptionDefault? Exemption, bool IsKr)
    {
        public LineTaxDefault TaxDefault(SalesOrderItemRow item) => SalesOrderDefaults.TaxCode(
            CustomerTaxCodeId, ExemptTaxCodeId, IsKr ? item.VatKind != "EXEMPT" : item.Taxable, Exemption);

        public SalesOrderLineDefaultsDto Defaults(SalesOrderItemRow item, decimal qty)
        {
            var tax = TaxDefault(item);
            return new SalesOrderLineDefaultsDto(
                item.Id, item.ItemCd, item.ItemName, item.Unit, qty, SalesOrderDefaults.UnitPrice(item.LevelPrc, item.StdPrc), item.StdPrc,
                DiscountCode, DiscountCode is { } code ? DiscountRates[code] : 0m, tax.TaxCodeId, tax.Warning);
        }
    }
}
