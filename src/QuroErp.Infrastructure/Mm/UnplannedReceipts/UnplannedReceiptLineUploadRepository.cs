using System.Data;
using Dapper;
using QuroErp.Application.Mm.UnplannedReceipts;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.UnplannedReceipts;

/// <summary>Items of the signed-in company that an unplanned receipt line file names (MM-UC-024); another company's item is not found.</summary>
internal sealed class UnplannedReceiptLineUploadRepository : IUnplannedReceiptLineUploadRepository
{
    private const string SelectItems = """
        SELECT i.id, i.item_cd, i.item_name, i.type AS item_type, i.unit, i.valid_flag
        FROM bc_item i
        WHERE i.company_id = @CompanyId AND i.item_cd = ANY(@ItemCds)
        """;

    public async Task<IReadOnlyList<UnplannedReceiptItemRow>> FindItemsAsync(
        IReadOnlyCollection<string> itemCds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        itemCds.Count == 0
            ? []
            : (await transaction.Connection!.QueryAsync<UnplannedReceiptItemRow>(
                CompanySql.Command(SelectItems, companyId, new { ItemCds = itemCds.ToArray() }, transaction, cancellationToken))).AsList();
}
