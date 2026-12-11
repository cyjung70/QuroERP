using System.Data;
using System.Globalization;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Contracts.Mm.PurchaseOrders;
using QuroErp.Contracts.Mm.PurchaseSimulations;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.PurchaseOrders;
using QuroErp.Domain.Mm.PurchaseSimulations;

namespace QuroErp.Application.Mm.PurchaseSimulations;

/// <summary>Renders the source list export as one XLSX sheet (MM-BR-509).</summary>
public interface IPurchaseSimulationDocument
{
    /// <param name="qtyDecimals">MM quantity decimals of the company (BC-BR-423).</param>
    byte[] Excel(IReadOnlyList<PurchaseSimulationSourceDto> rows, int qtyDecimals, CultureInfo culture);
}

/// <summary>
/// Purchase simulation (MM-UC-002): the source list and its export, a purchase order from the chosen lines, and saved
/// simulations (find, open, change, delete). The calculation is PurchaseSimulationRules; the purchase order is saved by
/// PurchaseOrderService in one transaction and follows its rules (MM-BR-011~017).
/// </summary>
public sealed class PurchaseSimulationService(
    IPurchaseSimulationRepository simulations,
    IPurchaseOrderRepository orders,
    PurchaseOrderService purchaseOrders,
    ILocalizationRepository localization,
    IPurchaseSimulationDocument document,
    DocumentNumberService numbers,
    IBusinessClock clock,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <summary>The simulation, a line, an item or the vendor does not exist. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    private const string ExportFileName = "purchase-simulation.xlsx";

    /// <summary>The source list for today in the company time zone (MM-BR-501~506).</summary>
    public async Task<IReadOnlyList<PurchaseSimulationSourceDto>> SourcesAsync(PurchaseSimulationSourceQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await CalculateAsync(Filter(query), query.Offset ?? 0m, clock.Today(), uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(ToDto)];
    }

    /// <summary>The source list rows with a recommended quantity above 0 as XLSX, titles in the request language (MM-BR-509).</summary>
    public async Task<PrintFile> ExportAsync(PurchaseSimulationSourceQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await CalculateAsync(Filter(query), query.Offset ?? 0m, clock.Today(), uow.Transaction, cancellationToken);
        var place = await localization.FindCompanyAsync(companyContext.CompanyId, uow.Transaction, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var policy = new DecimalPolicy(
            place?.CountryCode ?? CountryProfiles.Us,
            settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))), [], new Dictionary<string, string?>());
        var content = document.Excel(
            [.. PurchaseSimulationRules.ExportRows(rows).Select(ToDto)], policy.SettingOf(DecimalModule.Mm).QtyDecimals, culture);
        return new PrintFile(content, ExportFileName, PurchaseOrderPrintService.XlsxType);
    }

    /// <summary>
    /// One draft purchase order (DR) for the vendor with the chosen lines, dated today (MM-BR-508, MM-BR-513). Unit prices are the
    /// vendor's price group prices, else the items' standard purchase prices. The checks of PurchaseOrderService apply and
    /// nothing is saved when one fails.
    /// </summary>
    /// <exception cref="DomainException">Common-E-005 without vendor or lines; MM-E-507; Common-E-006 for an unknown vendor; the purchase order checks.</exception>
    public async Task<SimulationPurchaseOrderDto> CreatePurchaseOrderAsync(
        CreateSimulationPurchaseOrderRequest request, string user, CancellationToken cancellationToken)
    {
        var lines = (request.Lines ?? []).Select(l => new SimulationOrderLine(l.ItemId, l.OrderQty)).ToList();
        PurchaseSimulationRules.EnsureOrderable(request.VendorId, lines);
        var vendorId = request.VendorId!.Value;

        IReadOnlyDictionary<long, VendorPriceReference> prices;
        await using (var uow = await unitOfWork.BeginAsync(cancellationToken))
        {
            var vendor = await orders.FindVendorAsync(vendorId, companyContext.CompanyId, uow.Transaction, cancellationToken)
                ?? throw new DomainException(NotFoundCode, vendorId);
            prices = (await orders.FindVendorPricesAsync(
                    vendor.VendorPrice ?? string.Empty, [.. lines.Select(l => l.ItemId).Distinct()], companyContext.CompanyId, uow.Transaction,
                    cancellationToken))
                .ToDictionary(p => p.ItemId);
            await uow.CommitAsync(cancellationToken);
        }

        var order = new SavePurchaseOrderRequest(
            vendorId, clock.Today(), null, null, null, null, null, null, null, null,
            [.. lines.Select(l => new SavePurchaseOrderLineRequest(
                null, l.ItemId, null, l.OrderQty, UnitPrice(prices.GetValueOrDefault(l.ItemId)), 0m, null, null, null))],
            null, UpdateVendorPrice: false);
        var po = await purchaseOrders.CreateAsync(order, user, cancellationToken);
        return new SimulationPurchaseOrderDto(po.Id, po.PoNo);
    }

    /// <summary>Newest first, at most 200 rows (MM-BR-511).</summary>
    public async Task<IReadOnlyList<PurchaseSimulationSummaryDto>> SearchAsync(PurchaseSimulationSearchQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await simulations.SearchAsync(query, PurchaseSimulationRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new PurchaseSimulationSummaryDto(r.Id, r.PsNo, r.PsDt, r.Remarks, r.LineCount, r.UpdatedAt))];
    }

    /// <summary>The saved values, not calculated again (MM-BR-511).</summary>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<PurchaseSimulationDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Calculates the rows of the given items for today again and saves them with their order quantities as one simulation with the
    /// next PS number of the month, in one transaction (MM-BR-510). Stock and purchase orders do not change.
    /// </summary>
    /// <exception cref="DomainException">Common-E-005 without lines; MM-E-507 for a negative quantity; Common-E-006 for an item that is not a simulation item.</exception>
    public async Task<PurchaseSimulationDto> CreateAsync(SavePurchaseSimulationRequest request, string user, CancellationToken cancellationToken)
    {
        var lines = request.Lines ?? [];
        PurchaseSimulationRules.EnsureSavable([.. lines.Select(l => l.OrderQty ?? 0m)], requireLines: true);
        var today = clock.Today();

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var sources = (await CalculateAsync(
                new SimulationItemFilter(null, null, null, [.. lines.Select(l => l.ItemId).Distinct()]), request.Offset ?? 0m, today, uow.Transaction,
                cancellationToken))
            .ToDictionary(s => s.ItemId);
        var writes = lines.Select(l => sources.TryGetValue(l.ItemId, out var source)
                ? new PurchaseSimulationLineWrite(source, l.OrderQty ?? source.EstimatedPoQty)
                : throw new DomainException(NotFoundCode, l.ItemId))
            .ToList();
        var psNo = await numbers.NextAsync(DocumentNumberFormat.PurchaseSimulation, today, user, uow.Transaction, cancellationToken);
        var id = await simulations.InsertAsync(psNo, today, Clean(request.Remarks), writes, user, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Changes the remarks and the order quantities and deletes the lines left out (MM-BR-512).</summary>
    /// <exception cref="DomainException">MM-E-507 for a negative quantity; Common-E-006 for a line of another simulation.</exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<PurchaseSimulationDto> UpdateAsync(long id, UpdatePurchaseSimulationRequest request, string user, CancellationToken cancellationToken)
    {
        var lines = request.Lines ?? [];
        PurchaseSimulationRules.EnsureSavable([.. lines.Select(l => l.OrderQty)], requireLines: false);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        await LockAsync(id, request.UpdatedAt, uow.Transaction, cancellationToken);
        var stored = (await simulations.FindLinesAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken)).Select(l => l.Id).ToHashSet();
        if (lines.FirstOrDefault(l => !stored.Contains(l.Id)) is { } unknown)
        {
            throw new DomainException(NotFoundCode, unknown.Id);
        }
        if (!await simulations.UpdateAsync(
                id, Clean(request.Remarks), lines, request.UpdatedAt, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Deletes the simulation and its lines (MM-BR-512).</summary>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        await LockAsync(id, updatedAt, uow.Transaction, cancellationToken);
        if (!await simulations.DeleteAsync(id, updatedAt, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await uow.CommitAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<SimulationSource>> CalculateAsync(
        SimulationItemFilter filter, decimal offset, DateOnly today, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var items = await simulations.FindItemsAsync(filter, companyId, transaction, cancellationToken);
        if (items.Count == 0)
        {
            return [];
        }
        var ids = items.Select(i => i.ItemId).ToList();
        var months = PurchaseSimulationRules.MonthsOf(today);
        var sales = await simulations.FindSalesAsync(ids, months.M2From, months.Today, companyId, transaction, cancellationToken);
        var salesOrders = await simulations.FindOpenSalesOrderLinesAsync(ids, companyId, transaction, cancellationToken);
        var purchaseOrderLines = await simulations.FindOpenPurchaseOrderLinesAsync(ids, companyId, transaction, cancellationToken);
        return PurchaseSimulationRules.Calculate(items, sales, salesOrders, purchaseOrderLines, offset, today);
    }

    private async Task LockAsync(long id, DateTimeOffset updatedAt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await simulations.FindAsync(id, forUpdate: true, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        if (row.UpdatedAt != updatedAt)
        {
            throw new ConcurrencyException();
        }
    }

    private async Task<PurchaseSimulationDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var r = await simulations.FindAsync(id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await simulations.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        return new PurchaseSimulationDto(
            r.Id, r.PsNo, r.PsDt, r.Remarks,
            [.. lines.Select(l => new PurchaseSimulationLineDto(
                l.Id, l.Seq, l.ItemId, l.ItemCd, l.ItemName, l.M2Qty, l.M1Qty, l.M0Qty, l.M2Qty + l.M1Qty + l.M0Qty, l.OpenSoQty, l.OpenPoQty,
                l.RopQty, l.OnhandQty, l.EstimatedPoQty, l.OrderQty))],
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy);
    }

    // MM-BR-508: the vendor's price group price, else the standard purchase price; 0 leaves it to MM-E-012 (MM-BR-011)
    private static decimal UnitPrice(VendorPriceReference? reference) => reference?.GroupPrc ?? reference?.StdPrc ?? 0m;

    private static SimulationItemFilter Filter(PurchaseSimulationSourceQuery query) =>
        new(Clean(query.ItemClass), Clean(query.ItemCd)?.ToUpperInvariant(), PurchaseSimulationRules.ValidFlagFilter(query.ValidFlag));

    private static PurchaseSimulationSourceDto ToDto(SimulationSource s) => new(
        s.ItemId, s.ItemCd, s.ItemName, s.ItemClass, s.M2Qty, s.M1Qty, s.M0Qty, s.SalesTotalQty, s.OpenSoQty, s.OpenPoQty, s.RopQty,
        s.OffsetRopQty, s.OnhandQty, s.AvailableQty, s.DiffQty, s.EstimatedPoQty);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
