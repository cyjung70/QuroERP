using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>
/// The order lines of the lost sales order report: closed (CL) orders with an order date from From to To, of items of ItemType,
/// ItemClass and the use flag Valid (Y or N; null is any), and an item code starting with ItemCdPrefix (upper case).
/// </summary>
public sealed record LostOrderFilter(
    DateOnly From, DateOnly To, string? ItemType, string? ItemClass, string? Valid, string? ItemCdPrefix);

/// <summary>Reads of the lost sales order report (SD-UC-008, SD-UC-009). Every read is the signed-in company's.</summary>
public interface ILostSalesOrderRepository
{
    /// <summary>The lines of the closed orders of the filter, with each item's current stock (SD-BR-962, SD-BR-963).</summary>
    Task<IReadOnlyList<LostOrderLine>> FindLinesAsync(
        LostOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The shipment lines, not void, of those order lines: directly or through a bill-first invoice line (SD-BR-176).</summary>
    Task<IReadOnlyList<OpenOrderShipment>> FindShipmentsAsync(
        LostOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Lost sales order report (SD-UC-008) and its detail (SD-UC-009): per item class the closed orders' order, shipped and lost qty
/// and amounts, or the lost order lines, amounts in the base currency (SD-BR-962, SD-BR-963, SD-BR-981). Read only. The screen,
/// PDF and Excel use these rows.
/// </summary>
public sealed class LostSalesOrderService(
    ILostSalesOrderRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The item classes of the conditions.</summary>
    public async Task<IReadOnlyList<LostSalesOrderRowDto>> SummaryAsync(LostSalesOrderQuery query, CancellationToken cancellationToken)
    {
        var (lines, shipments, baseCurrency, rounder) = await ReadAsync(FilterOf(query, detail: false), cancellationToken);
        return [.. LostSalesOrderReport.Summarize(lines, shipments, baseCurrency, rounder)
            .Select(c => new LostSalesOrderRowDto(c.ItemClass, c.SoQty, c.SoAmt, c.SalesQty, c.SalesAmt, c.LostQty, c.LostAmt))];
    }

    /// <summary>The lost order lines of the conditions.</summary>
    public async Task<IReadOnlyList<LostSalesOrderDetailRowDto>> DetailAsync(LostSalesOrderQuery query, CancellationToken cancellationToken)
    {
        var (lines, shipments, baseCurrency, rounder) = await ReadAsync(FilterOf(query, detail: true), cancellationToken);
        return [.. LostSalesOrderReport.Detail(lines, shipments, baseCurrency, rounder)
            .Select(d => new LostSalesOrderDetailRowDto(
                d.SalesOrderLineId, d.ItemClass, d.ItemCd, d.ItemName, d.SoNo, d.CustomerName, d.SoDt, d.DueDt, d.OnhandQty, d.SoQty,
                d.ShippedQty, d.LostQty, d.SoPrc, d.CurrencyCode, d.LostAmt))];
    }

    /// <summary>The order date period of the query: the given dates, 7 days ago to today by default (SD-BR-962, SD-UC-008-T02).</summary>
    public (DateOnly From, DateOnly To) PeriodOf(LostSalesOrderQuery query) =>
        LostSalesOrderReport.Period(query.FromDt, query.ToDt, clock.Today());

    /// <summary>Y or N from the use flag condition, null for any other value (DISPLAY_OPTIONS ALL).</summary>
    public static string? ValidOf(string? validFlag) =>
        Clean(validFlag)?.ToUpperInvariant() is { } flag && flag is "Y" or "N" ? flag : null;

    private LostOrderFilter FilterOf(LostSalesOrderQuery query, bool detail)
    {
        var (from, to) = PeriodOf(query);
        return new LostOrderFilter(
            from, to, Clean(query.ItemType), Clean(query.ItemClass), ValidOf(query.ValidFlag),
            detail ? Clean(query.ItemCd)?.ToUpperInvariant() : null);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<(IReadOnlyList<LostOrderLine>, IReadOnlyList<OpenOrderShipment>, string, IAmountRounder)> ReadAsync(
        LostOrderFilter filter, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var lines = await repository.FindLinesAsync(filter, companyId, tx, cancellationToken);
        var shipments = lines.Count == 0 ? [] : await repository.FindShipmentsAsync(filter, companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        return (lines, shipments, baseCurrency, rounder);
    }
}
