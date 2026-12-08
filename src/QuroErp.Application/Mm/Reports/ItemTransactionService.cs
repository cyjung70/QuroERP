using System.Data;
using System.Globalization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Mm.Reports;

/// <summary>The item of the report: its code and name.</summary>
public sealed record ItemTransactionItem(long ItemId, string ItemCd, string? ItemName);

/// <summary>Reads of the item transaction report (MM-UC-025). Every read is the signed-in company's.</summary>
public interface IItemTransactionRepository
{
    /// <summary>The company's item, or null.</summary>
    Task<ItemTransactionItem?> FindItemAsync(long itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The item's lines of the nine document types dated in the period (both days included), Void documents left out (MM-BR-819).
    /// </summary>
    Task<IReadOnlyList<ItemTransactionLine>> FindLinesAsync(
        long itemId, ItemTransactionPeriod period, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Item transaction report (MM-UC-025): an item's purchase orders, receipts, unplanned receipts, stock transfers, sales orders,
/// shipments, invoices, Credit Memos and stock counts in a period, newest first (MM-BR-819). Read only. The screen and PDF use
/// these rows.
/// </summary>
public sealed class ItemTransactionService(
    IItemTransactionRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext, IBusinessClock clock)
{
    /// <summary>A required condition is missing. Arg: its name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>A condition has a wrong value. Args: its name, the value.</summary>
    public const string InvalidCode = "Common-E-002";

    /// <summary>The rows of the item in the period; none for an item of another company.</summary>
    /// <exception cref="BadRequestException">Common-E-005 without itemId; Common-E-002 when from is after to.</exception>
    public async Task<IReadOnlyList<ItemTransactionRowDto>> RowsAsync(ItemTransactionQuery query, CancellationToken cancellationToken) =>
        (await LoadAsync(query, cancellationToken)).Rows;

    /// <summary>The period of the query: the given days or the default (MM-BR-819).</summary>
    public ItemTransactionPeriod PeriodOf(ItemTransactionQuery query) => ItemTransactionRules.PeriodOf(query.From, query.To, clock.Today());

    /// <summary>The item, the period and the rows, for the print.</summary>
    /// <exception cref="BadRequestException">The checks of <see cref="RowsAsync"/>.</exception>
    public async Task<(ItemTransactionItem? Item, ItemTransactionPeriod Period, IReadOnlyList<ItemTransactionRowDto> Rows)> LoadAsync(
        ItemTransactionQuery query, CancellationToken cancellationToken)
    {
        var itemId = query.ItemId ?? throw new BadRequestException(RequiredCode, "itemId");
        var period = PeriodOf(query);
        if (period.From > period.To)
        {
            throw new BadRequestException(InvalidCode, "to", period.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var item = await repository.FindItemAsync(itemId, companyContext.CompanyId, tx, cancellationToken);
        var lines = item is null ? [] : await repository.FindLinesAsync(itemId, period, companyContext.CompanyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return (item, period,
        [
            .. ItemTransactionRules.Build(lines).Select(r => new ItemTransactionRowDto(
                r.DocDt, r.DocNo, r.Type, r.DocId, r.PartnerName, r.WarehouseCode, r.Qty, r.Amount, r.CurrencyCode)),
        ]);
    }
}
