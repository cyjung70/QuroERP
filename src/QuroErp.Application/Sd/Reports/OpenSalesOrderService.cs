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
/// The orders of the open sales order report: order date from From to To, status not CL, the customer name starting with
/// CNamePrefix (upper case), and one customer when CustomerId is set.
/// </summary>
public sealed record OpenOrderFilter(DateOnly From, DateOnly To, string? CNamePrefix, long? CustomerId);

/// <summary>Reads of the open sales order report (SD-UC-006, SD-UC-007). Every read is the signed-in company's.</summary>
public interface IOpenSalesOrderRepository
{
    /// <summary>The lines of the orders of the filter (SD-BR-960).</summary>
    Task<IReadOnlyList<OpenOrderLine>> FindLinesAsync(
        OpenOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The shipment lines, not void, of those order lines: directly or through a bill-first invoice line (SD-BR-176).</summary>
    Task<IReadOnlyList<OpenOrderShipment>> FindShipmentsAsync(
        OpenOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The customer's name, or null when the company has no such customer.</summary>
    Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Open sales order report (SD-UC-006) and its detail (SD-UC-007): per customer the order, shipped and remaining amounts, or the
/// order lines still to ship, in the base currency (SD-BR-960, SD-BR-961, SD-BR-981). Read only. The screen, PDF and Excel use
/// these rows.
/// </summary>
public sealed class OpenSalesOrderService(
    IOpenSalesOrderRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The customers of the period.</summary>
    public async Task<IReadOnlyList<OpenSalesOrderRowDto>> SummaryAsync(OpenSalesOrderQuery query, CancellationToken cancellationToken)
    {
        var (lines, shipments, baseCurrency, rounder) = await ReadAsync(FilterOf(query, detail: false), cancellationToken);
        return [.. OpenSalesOrderReport.Summarize(lines, shipments, baseCurrency, rounder)
            .Select(c => new OpenSalesOrderRowDto(c.CustomerId, c.CustomerName, c.SoAmt, c.ShippedAmt, c.RemainAmt))];
    }

    /// <summary>The order lines still to ship, of one customer or of every customer of the conditions.</summary>
    public async Task<IReadOnlyList<OpenSalesOrderDetailRowDto>> DetailAsync(OpenSalesOrderQuery query, CancellationToken cancellationToken)
    {
        var (lines, shipments, baseCurrency, rounder) = await ReadAsync(FilterOf(query, detail: true), cancellationToken);
        return [.. OpenSalesOrderReport.Detail(lines, shipments, baseCurrency, rounder)
            .Select(d => new OpenSalesOrderDetailRowDto(
                d.SalesOrderLineId, d.CustomerId, d.CustomerName, d.ItemCd, d.ItemName, d.SoNo, d.SoDt, d.DueDt, d.SoQty, d.ShippedQty,
                d.RemainQty, d.SoPrc, d.CurrencyCode, d.RemainAmt))];
    }

    /// <summary>The order date period of the query: the given dates, 7 days ago to today by default (SD-BR-960, SD-UC-006-T02).</summary>
    public (DateOnly From, DateOnly To) PeriodOf(OpenSalesOrderQuery query) => OpenSalesOrderReport.Period(query.FromDt, query.ToDt, clock.Today());

    private OpenOrderFilter FilterOf(OpenSalesOrderQuery query, bool detail)
    {
        var (from, to) = PeriodOf(query);
        var name = string.IsNullOrWhiteSpace(query.CName) ? null : query.CName.Trim().ToUpperInvariant();
        return new OpenOrderFilter(from, to, name, detail ? query.CustomerId : null);
    }

    private async Task<(IReadOnlyList<OpenOrderLine>, IReadOnlyList<OpenOrderShipment>, string, IAmountRounder)> ReadAsync(
        OpenOrderFilter filter, CancellationToken cancellationToken)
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
