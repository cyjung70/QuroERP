using System.Data;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Mm.Reports;

/// <summary>Item conditions of the inventory aging report. WarehouseId limits the quantities and deliveries to one warehouse.</summary>
public sealed record InventoryAgingFilter(string? ItemClass, long? WarehouseId);

/// <summary>Reads of the inventory aging report (MM-UC-012, MM-UC-013). Every read is the signed-in company's.</summary>
public interface IInventoryAgingRepository
{
    /// <summary>The company's last closed month (yyyyMM), or null.</summary>
    Task<string?> FindCloseYearMonthAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The code of the company's warehouse, or null.</summary>
    Task<string?> FindWarehouseCodeAsync(long warehouseId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The Inventory, Service and Set items that match the filter, each with its balance at the report date (MM-BR-604: the base
    /// month's closing plus the movements after it up to the report date) and its last delivery up to the report date, reversed
    /// deliveries left out (MM-BR-655).
    /// </summary>
    /// <param name="period">Its To is the report date; its base month is the last closed month before the report date's month.</param>
    Task<IReadOnlyList<InventoryAgingItem>> FindAsync(
        InventoryAgingFilter filter, InventoryStatementPeriod period, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);
}

/// <summary>
/// Inventory aging (MM-UC-012) and its detail by item (MM-UC-013): the qty at the report date in the term of the last delivery,
/// by item class or by item of one class (MM-BR-655, MM-BR-656). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class InventoryAgingService(
    IInventoryAgingRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext, IBusinessClock clock)
{
    /// <summary>The summary rows, one per item class.</summary>
    /// <exception cref="BadRequestException">MM-E-655 when the term days are less than 1.</exception>
    public Task<IReadOnlyList<InventoryAgingRowDto>> SummaryAsync(InventoryAgingQuery query, CancellationToken cancellationToken) =>
        LoadAsync(query, detail: false, cancellationToken);

    /// <summary>The detail rows, one per item of the item class.</summary>
    /// <exception cref="BadRequestException">
    /// Common-E-005 (itemClass) when no item class is given (MM-BR-656); MM-E-655 when the term days are less than 1.
    /// </exception>
    public Task<IReadOnlyList<InventoryAgingRowDto>> DetailAsync(InventoryAgingQuery query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.ItemClass))
        {
            throw new BadRequestException(InventoryAgingRules.RequiredCode, "itemClass");
        }
        return LoadAsync(query, detail: true, cancellationToken);
    }

    /// <summary>The report date of the query: the given date, or today in the company time zone (MM-BR-655, MM-UC-012-T02).</summary>
    public DateOnly ReportDateOf(InventoryAgingQuery query) => query.CurDt ?? clock.Today();

    /// <summary>The term days of the query: the given days, or 15 (MM-BR-655).</summary>
    /// <exception cref="BadRequestException">MM-E-655 when the term days are less than 1.</exception>
    public static int TermsOf(InventoryAgingQuery query)
    {
        var terms = query.Terms ?? InventoryAgingRules.DefaultTerms;
        if (terms < 1)
        {
            throw new BadRequestException(InventoryAgingRules.TermsCode, "1");
        }
        return terms;
    }

    private async Task<IReadOnlyList<InventoryAgingRowDto>> LoadAsync(InventoryAgingQuery query, bool detail, CancellationToken cancellationToken)
    {
        var terms = TermsOf(query);
        var reportDate = ReportDateOf(query);
        var filter = new InventoryAgingFilter(detail ? Clean(query.ItemClass) : null, query.WarehouseId);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var closeYearMonth = await repository.FindCloseYearMonthAsync(companyContext.CompanyId, tx, cancellationToken);
        var period = InventoryStatementPeriod.Of(reportDate, closeYearMonth);
        var items = await repository.FindAsync(filter, period, companyContext.CompanyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return
        [
            .. InventoryAgingRules.Build(items, reportDate, terms, detail).Select(r => new InventoryAgingRowDto(
                r.ItemClass, r.ItemId, r.ItemCd, r.ItemName, r.Term1Qty, r.Term2Qty, r.Term3Qty, r.Term4Qty, r.Term5Qty, r.Term6Qty)),
        ];
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
