using System.Data;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.PurchaseRequests;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.PurchaseOrders;
using QuroErp.Domain.Bc.BusinessPlaces;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.PurchaseOrders;
using QuroErp.Domain.Mm.Warehouses;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Validation;
using FieldRules = QuroErp.Validation.DocumentRules;

namespace QuroErp.Application.Mm.PurchaseOrders;

/// <summary>
/// Purchase orders (MM-UC-003): list, find, save, delete, approve, close and cancel. Every write locks the header row and
/// checks updatedAt (409). Saves ask the vendor price question (MM-BR-016). Lines imported from purchase requests are checked and
/// the requests' ordered quantities and status follow every save, delete and cancel (MM-BR-553~555).
/// </summary>
public sealed class PurchaseOrderService(
    IPurchaseOrderRepository orders,
    ITaxRepository taxes,
    ITaxRateProvider taxRates,
    ILocalizationRepository localization,
    IBusinessPlaceRepository businessPlaces,
    DocumentNumberService numbers,
    IWarehouseRepository warehouseMasters,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    PurchaseRequestLinks requestLinks)
{
    /// <summary>The purchase order does not exist. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    public async Task<IReadOnlyList<PurchaseOrderSummaryDto>> SearchAsync(PurchaseOrderSearchQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await orders.SearchAsync(query, PurchaseOrderRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return rows.Select(r => new PurchaseOrderSummaryDto(r.Id, r.PoNo, r.Status, r.PoDt, r.VendorId, r.VendorName, r.CurrencyCode, r.TotPoAmt))
            .ToList();
    }

    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<PurchaseOrderDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Saves a new draft with the next PO number of the order date's month (MM-BR-017, MM-BR-019).</summary>
    /// <exception cref="DomainException">MM-E-011, 012, 014, 025, 026, 027, 031, MM-E-554, MM-E-710; Common-E-005, Common-E-006; BC-E-412, BC-E-513.</exception>
    /// <exception cref="ConfirmationRequiredException">MM-W-016 when the vendor price question is not answered yet (MM-BR-016).</exception>
    /// <exception cref="BadRequestException">400 BC-E-321 when there is no default business place.</exception>
    public async Task<PurchaseOrderDto> CreateAsync(SavePurchaseOrderRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        // BC-BR-545: the tax amount is calculated, never sent
        DocumentValidation.EnsureNotEntered(FieldRules.PurchaseOrderRules.Set, request, request.Lines);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var write = await PrepareAsync(
            request, previousCurrencyCode: null, PoStatus.Draft, revisionNo: 0, stored: null, storedTaxIncluded: null, user, uow.Transaction,
            cancellationToken);
        write = WithRequestLinks(write, []);
        await requestLinks.EnsureImportAsync(null, request.VendorId, LinkLines(write.Lines), [], uow.Transaction, cancellationToken);
        // BC-BR-321: a new document belongs to the default business place; the screen does not choose it
        var businessPlaceId = await businessPlaces.FindDefaultIdAsync(companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new BadRequestException(BusinessPlaceRules.NotFoundCode);
        var poNo = await numbers.NextAsync(DocumentNumberFormat.PurchaseOrder, request.PoDt, user, uow.Transaction, cancellationToken);
        var id = await orders.InsertAsync(poNo, businessPlaceId, write, user, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await requestLinks.RecalculateAsync(write.Lines.Select(l => l.PurchaseRequestLineId), uow.Transaction, cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Saves a DR or PO order with nothing received; a PO stays approved and counts a revision (MM-BR-013, MM-BR-021).</summary>
    /// <exception cref="DomainException">MM-E-013 and the checks of <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConcurrencyException">updatedAt is missing or differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<PurchaseOrderDto> UpdateAsync(long id, SavePurchaseOrderRequest request, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, request.UpdatedAt ?? default, uow.Transaction, cancellationToken);
        // BC-BR-545: the tax amount is calculated, never sent
        DocumentValidation.EnsureNotEntered(FieldRules.PurchaseOrderRules.Set, request, request.Lines);
        var lines = await orders.FindLinesAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var po = ToDomain(row, lines, targetStatus: null);
        PoStatusRules.EnsureEditable(po);
        var write = await PrepareAsync(
            request, lines.Count > 0 ? row.CurrencyCode : null, po.Status, PoEntryRules.RevisionAfterSave(po.Status, row.RevisionNo),
            new StoredWarehouses(row.WarehouseId, lines.ToDictionary(l => l.Id, l => l.WarehouseId)), row.TaxIncluded, user, uow.Transaction,
            cancellationToken);
        write = WithRequestLinks(write, lines);
        await requestLinks.EnsureImportAsync(
            id, request.VendorId, LinkLines(write.Lines), [.. lines.Select(l => new PurchaseOrderLinkLine(l.Seq, l.ItemId, l.PoQty, l.PurchaseRequestLineId))],
            uow.Transaction, cancellationToken);
        if (!await orders.UpdateAsync(id, write, row.UpdatedAt, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await requestLinks.RecalculateAsync(
            lines.Select(l => l.PurchaseRequestLineId).Concat(write.Lines.Select(l => l.PurchaseRequestLineId)), uow.Transaction, cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <exception cref="DomainException">MM-E-013 when the order is not DR or PO, or something was received.</exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, updatedAt, uow.Transaction, cancellationToken);
        var lines = await orders.FindLinesAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken);
        PoStatusRules.EnsureEditable(ToDomain(row, lines, targetStatus: null));
        if (!await orders.DeleteAsync(id, updatedAt, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        // MM-BR-555: the requests the order took from get their quantity back
        await requestLinks.RecalculateAsync(lines.Select(l => l.PurchaseRequestLineId), uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    /// <summary>DR → PO (MM-BR-020).</summary>
    /// <exception cref="DomainException">MM-E-020 for another status or an order without lines.</exception>
    public Task<PurchaseOrderDto> ApproveAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken) =>
        ChangeStatusAsync(id, updatedAt, user, PoStatus.Approved, PoStatusRules.EnsureApprove, cancellationToken);

    /// <summary>PO or RE → MC (MM-BR-022).</summary>
    /// <exception cref="DomainException">MM-E-022 for another status.</exception>
    public Task<PurchaseOrderDto> CloseAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken) =>
        ChangeStatusAsync(id, updatedAt, user, PoStatus.Closed, PoStatusRules.EnsureClose, cancellationToken);

    /// <summary>PO with nothing received → CN (MM-BR-023).</summary>
    /// <exception cref="DomainException">MM-E-023 for another status or when something was received.</exception>
    public Task<PurchaseOrderDto> CancelAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken) =>
        ChangeStatusAsync(id, updatedAt, user, PoStatus.Cancelled, PoStatusRules.EnsureCancel, cancellationToken);

    private async Task<PurchaseOrderDto> ChangeStatusAsync(
        long id, DateTimeOffset updatedAt, string user, PoStatus target, Action<PurchaseOrder> ensure, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, updatedAt, uow.Transaction, cancellationToken);
        var lines = await orders.FindLinesAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var po = ToDomain(row, lines, target.ToCode());
        ensure(po);
        PoStatusRules.EnsureTransition(po.Status, target);
        if (!await orders.SetStatusAsync(id, target, updatedAt, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        if (target == PoStatus.Cancelled)
        {
            // MM-BR-023, MM-BR-553: a cancelled order's lines no longer count as ordered on the requests
            await requestLinks.RecalculateAsync(lines.Select(l => l.PurchaseRequestLineId), uow.Transaction, cancellationToken);
        }
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    private async Task<PurchaseOrderRow> LockAsync(long id, DateTimeOffset updatedAt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await orders.FindAsync(id, forUpdate: true, companyContext.CompanyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        return row.UpdatedAt == updatedAt ? row : throw new ConcurrencyException();
    }

    // A status outside PO_STATUS cannot change (MM-BR-019): edit and delete answer MM-E-013, status actions MM-E-019
    private static PurchaseOrder ToDomain(PurchaseOrderRow row, IReadOnlyList<PurchaseOrderLineRow> lines, string? targetStatus)
    {
        if (!PoStatusCode.TryParse(row.Status, out var status))
        {
            throw targetStatus is null
                ? new DomainException(PoStatusRules.NotEditableCode, row.PoNo)
                : new DomainException(PoStatusRules.InvalidTransitionCode, row.Status, targetStatus);
        }
        return new PurchaseOrder(row.PoNo, status, [.. lines.Select(l => new PoLine(l.Seq, l.PoQty, l.PoPrc, l.DcRate, l.ReceivedQty))]);
    }

    // Applies the defaults (MM-BR-026, MM-BR-031, BC-BR-542), reads the masters, lets the Domain check and compute, and
    // answers the vendor price question (MM-BR-016)
    private async Task<PurchaseOrderWrite> PrepareAsync(
        SavePurchaseOrderRequest request, string? previousCurrencyCode, PoStatus status, int revisionNo, StoredWarehouses? stored,
        bool? storedTaxIncluded, string user, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var vendor = await orders.FindVendorAsync(request.VendorId, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new DomainException(PoEntryRules.NotFoundCode, request.VendorId);
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var currencies = (await localization.FindCurrenciesAsync(transaction, cancellationToken)).Where(c => c.UseYn);
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        // BC-BR-424: amounts and tax use the MM module rounding mode; HALF_UP when the setting row is missing
        var mm = (await localization.FindDecimalSettingsAsync(companyContext.CompanyId, transaction, cancellationToken)).FirstOrDefault(d => d.Module == DecimalModule.Mm);
        var settings = new PurchaseOrderSettings(
            baseCurrency, company?.TaxCalcMode ?? TaxCalcMode.Document, mm is null ? RoundingMode.HalfUp : Rounding.ParseMode(mm.RoundingMode));

        // BC-BR-549, BC-BR-550: the sent flag, else the saved order's, else the vendor's, else the company default. US is always false
        var country = company?.CountryCode ?? CountryProfiles.Us;
        if (!TaxIncludedRules.Allowed(country, request.TaxIncluded == true))
        {
            throw new BadRequestException(TaxIncludedRules.UsCompanyCode);
        }
        var taxIncluded = TaxIncludedRules.Resolve(
            request.TaxIncluded, storedTaxIncluded,
            () => TaxIncludedRules.Default(country, [], vendor.TaxIncluded, company?.TaxIncludedDefault ?? false));
        var header = new PurchaseOrderHeader(
            request.VendorId, request.PoDt, Clean(request.CurrencyCode) ?? vendor.CurrencyCode ?? baseCurrency, request.ExchangeRate ?? 1m,
            Clean(request.Incoterms)?.ToUpperInvariant(), request.DueDt, request.WarehouseId, Clean(request.PaymentTerms), Clean(request.Buyer),
            Clean(request.Remarks), taxIncluded);
        var lines = request.Lines.Select(l => new PurchaseOrderLineInput(
            l.Id, l.ItemId, Clean(l.ItemName), l.PoQty, l.PoPrc, l.DcRate, l.DueDt ?? header.DueDt, l.WarehouseId ?? header.WarehouseId,
            l.TaxCodeId ?? vendor.TaxCodeId ?? 0, l.PurchaseRequestLineId)).ToList();

        var itemTypes = await orders.FindItemTypesAsync([.. lines.Select(l => l.ItemId).Distinct()], companyContext.CompanyId, transaction, cancellationToken);
        var warehouseIds = lines.Select(l => l.WarehouseId).Append(header.WarehouseId).OfType<long>().Distinct().ToList();
        // MM-BR-710: the PO warehouse becomes the receipt warehouse, so users cannot pick the consignment warehouse
        WarehouseRules.EnsureUserSelectable(
            warehouseIds.Select(id => (long?)id), await warehouseMasters.FindConsignmentAsync(companyContext.CompanyId, transaction, cancellationToken));
        var warehouses = await orders.FindUsableWarehousesAsync(warehouseIds, companyContext.CompanyId, transaction, cancellationToken);
        var taxCodes = await taxes.FindTaxCodesAsync([.. lines.Select(l => l.TaxCodeId).Distinct()], companyContext.CompanyId, transaction, cancellationToken);
        var rates = new Dictionary<long, TaxCodeRate>();
        foreach (var code in taxCodes.Where(c => c.UseYn))
        {
            rates[code.Id] = await taxRates.GetRateAsync(code, request.PoDt, transaction, cancellationToken);
        }

        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        var (computed, totals) = PoEntryRules.Calculate(
            header, lines, previousCurrencyCode, new PurchaseOrderMasters(itemTypes, warehouses, rates, stored), settings, rounder);
        // BC-BR-552: group prices exclude VAT, so a VAT included order's prices are not compared with them
        if (!taxIncluded)
        {
            await AnswerVendorPriceQuestionAsync(
                request.UpdateVendorPrice, vendor.VendorPrice, header.CurrencyCode, baseCurrency, computed, user, transaction, cancellationToken);
        }
        return new PurchaseOrderWrite(header, totals, computed, status, revisionNo);
    }

    // MM-BR-016: unanswered → 422 MM-W-016 without saving; yes → the prices go to the vendor's group in this transaction
    private async Task AnswerVendorPriceQuestionAsync(
        bool? updateVendorPrice, string? vendorPrice, string currencyCode, string baseCurrency, IReadOnlyList<PurchaseOrderLine> lines,
        string user, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (updateVendorPrice == false || string.IsNullOrWhiteSpace(vendorPrice) || currencyCode != baseCurrency || lines.Count == 0)
        {
            return;
        }
        var references = await orders.FindVendorPricesAsync(
            vendorPrice, [.. lines.Select(l => l.ItemId).Distinct()], companyContext.CompanyId, transaction, cancellationToken);
        var changes = PoEntryRules.VendorPriceChanges(
            lines, vendorPrice, currencyCode, baseCurrency, references.ToDictionary(r => r.ItemId));
        if (changes.Count == 0)
        {
            return;
        }
        if (updateVendorPrice is null)
        {
            throw new ConfirmationRequiredException(
                PoEntryRules.VendorPriceWarningCode, PoEntryRules.UpdateVendorPriceField, string.Join(", ", changes.Select(c => c.ItemCd)));
        }
        await orders.UpsertVendorPricesAsync(vendorPrice, changes, user, companyContext.CompanyId, transaction, cancellationToken);
    }

    private async Task<PurchaseOrderDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var r = await orders.FindAsync(id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken) ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await orders.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        return new PurchaseOrderDto(
            r.Id, r.PoNo, r.Status, r.VendorId, r.VendorName, r.PoDt, r.CurrencyCode, r.ExchangeRate, r.Incoterms, r.DueDt, r.WarehouseId,
            r.PaymentTerms, r.Buyer, r.Remarks, lines.Sum(l => l.GrossAmt), lines.Sum(l => l.DcAmt), r.SupplyAmt, r.TaxAmt, r.TotPoAmt,
            r.TotBaseAmt, r.RevisionNo, r.ApprovedAt, r.ApprovedBy, r.ClosedAt, r.ClosedBy, r.CancelledAt, r.CancelledBy, r.ReceivedQty,
            lines.Select(l => new PurchaseOrderLineDto(
                l.Id, l.Seq, l.ItemId, l.ItemCd, l.ItemName, l.PoQty, l.PoPrc, l.GrossAmt, l.DcRate, l.DcAmt, l.PoAmt, l.TaxCodeId,
                l.SupplyAmt, l.TaxAmt, l.DueDt, l.WarehouseId, l.ReceivedQty, l.Unit, l.PurchaseRequestLineId, l.InvoicedQty)).ToList(),
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy, r.TaxIncluded);
    }

    // MM-BR-554: a new line takes the request line it was imported from; a saved line keeps the link it was added with
    private static PurchaseOrderWrite WithRequestLinks(PurchaseOrderWrite write, IReadOnlyList<PurchaseOrderLineRow> stored)
    {
        var links = stored.ToDictionary(l => l.Id, l => l.PurchaseRequestLineId);
        return write with
        {
            Lines = [.. write.Lines.Select(l => l with { PurchaseRequestLineId = l.Id is { } id ? links.GetValueOrDefault(id) : l.PurchaseRequestLineId })],
        };
    }

    private static List<PurchaseOrderLinkLine> LinkLines(IEnumerable<PurchaseOrderLine> lines) =>
        [.. lines.Select(l => new PurchaseOrderLinkLine(l.Seq, l.ItemId, l.PoQty, l.PurchaseRequestLineId))];

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
