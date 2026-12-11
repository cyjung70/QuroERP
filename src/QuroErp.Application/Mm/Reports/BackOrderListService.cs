using System.Data;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Mm.GoodsReceipts;

namespace QuroErp.Application.Mm.Reports;

/// <summary>Reads of the back order list (MM-UC-007). Every read is the signed-in company's.</summary>
public interface IBackOrderListRepository
{
    /// <summary>The item lines of the goods receipt with this number, with each item's type; empty when there is no such receipt.</summary>
    Task<IReadOnlyList<BackOrderReceiptLine>> FindReceiptLinesAsync(
        string grNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The lines of orders that are not closed for these items (MM-BR-151).</summary>
    Task<IReadOnlyList<BackOrderOrderLine>> FindOrderLinesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>Back order list (MM-UC-007): the orders waiting for the items of a goods receipt (MM-BR-151, MM-BR-152). Read only.</summary>
public sealed class BackOrderListService(IBackOrderListRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    /// <summary>The rows of the goods receipt; empty when the company has no receipt with that number.</summary>
    /// <exception cref="BadRequestException">Common-E-005 (grNo) when no goods receipt number is given.</exception>
    public async Task<IReadOnlyList<BackOrderRowDto>> ListAsync(BackOrderListQuery query, CancellationToken cancellationToken)
    {
        var grNo = BackOrderList.NormalizeGrNo(query.GrNo) ?? throw new BadRequestException(BackOrderList.RequiredCode, "grNo");

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var receiptLines = await repository.FindReceiptLinesAsync(grNo, companyId, tx, cancellationToken);
        long[] itemIds = [.. receiptLines.Select(l => l.ItemId).Distinct()];
        var orderLines = itemIds.Length == 0 ? [] : await repository.FindOrderLinesAsync(itemIds, companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return [.. BackOrderList.Build(receiptLines, orderLines)
            .Select(r => new BackOrderRowDto(
                r.ItemId, r.ItemCd, r.ItemName, r.GrQty, r.CustomerId, r.CustomerName, r.SalesOrderId, r.SoNo, r.SoDt, r.BoQty,
                r.SalesOrderPath))];
    }
}
