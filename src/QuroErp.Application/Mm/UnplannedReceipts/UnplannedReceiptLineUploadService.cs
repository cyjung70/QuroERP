using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.UnplannedReceipts;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.UnplannedReceipts;
using QuroErp.Domain.Mm.Warehouses;

namespace QuroErp.Application.Mm.UnplannedReceipts;

/// <summary>
/// Unplanned receipt line files (MM-UC-024, MM-BR-209~211): reads the file, checks every row against the item master and returns
/// the lines with the header warehouse, or only the error rows. Nothing is saved and no stock moves.
/// </summary>
public sealed class UnplannedReceiptLineUploadService(
    IUnplannedReceiptLineUploadRepository repository,
    IWarehouseRepository warehouses,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public const string RequiredCode = "Common-E-005";
    public const string NotFoundCode = "Common-E-006";

    /// <summary>All rows become lines, or none when any row is wrong (MM-BR-210).</summary>
    /// <exception cref="BadRequestException">MM-E-209 for a file over 1 MB or 1,000 lines (a file error).</exception>
    /// <exception cref="DomainException">Common-E-005 without a warehouse; MM-E-710 for the consignment warehouse.</exception>
    /// <exception cref="NotFoundException">Common-E-006 for a warehouse that does not exist or is not in use.</exception>
    public async Task<UnplannedReceiptLineUploadResult> ReadAsync(
        UnplannedReceiptLineUploadQuery query, string text, long byteLength, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var warehouseId = query.WarehouseId ?? throw new DomainException(RequiredCode, "warehouseId");
        var (rows, errors) = Parse(text, byteLength);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        // MM-BR-211, MM-BR-703: the lines take the header warehouse, a warehouse in use the user may pick (MM-BR-710)
        WarehouseRules.EnsureUserSelectable([warehouseId], await warehouses.FindConsignmentAsync(companyContext.CompanyId, tx, cancellationToken));
        var options = await warehouses.FindOptionsAsync(includeConsignment: false, includeInactive: false, companyContext.CompanyId, tx, cancellationToken);
        if (options.All(w => w.Id != warehouseId))
        {
            throw new NotFoundException(NotFoundCode, warehouseId);
        }
        var items = (await repository.FindItemsAsync([.. rows.Select(r => r.ItemCd).Distinct()], companyContext.CompanyId, tx, cancellationToken))
            .ToDictionary(i => i.ItemCd, StringComparer.Ordinal);
        await uow.CommitAsync(cancellationToken);

        var lines = new List<UnplannedReceiptUploadLineDto>(rows.Count);
        var all = errors.ToList();
        foreach (var row in rows)
        {
            var item = items.GetValueOrDefault(row.ItemCd);
            var reason = UnplannedReceiptLineFile.ItemReason(item is null ? null : new UnplannedReceiptFileItem(item.ItemType, item.ValidFlag));
            if (reason is not null)
            {
                all.Add(new UnplannedReceiptFileError(row.LineNo, UnplannedReceiptLineFile.ItemCdColumn, row.ItemCd, reason));
                continue;
            }
            lines.Add(new UnplannedReceiptUploadLineDto(
                row.LineNo, item!.Id, item.ItemCd, item.ItemName, item.ItemType, item.Unit, row.Qty, row.Amount, warehouseId));
        }
        // MM-BR-210: one wrong row and nothing is added; api.md "check only" counts every data row, blank lines left out
        var rowCount = rows.Count + errors.Count;
        return all.Count > 0
            ? new UnplannedReceiptLineUploadResult(
                rowCount, [], [.. all.OrderBy(e => e.LineNo).Select(e => new UnplannedReceiptUploadErrorDto(e.LineNo, e.Column, e.Value, e.Reason))],
                UnplannedReceiptLineFile.ErrorRowsCode)
            : new UnplannedReceiptLineUploadResult(rowCount, lines, [], null);
    }

    // MM-BR-209: a file over 1 MB or 1,000 lines is a file error, 400 like the other uploads
    private static (IReadOnlyList<UnplannedReceiptFileRow> Rows, IReadOnlyList<UnplannedReceiptFileError> Errors) Parse(string text, long byteLength)
    {
        try
        {
            return UnplannedReceiptLineFile.Parse(text, byteLength);
        }
        catch (DomainException e) when (e.Code == UnplannedReceiptLineFile.FileCode)
        {
            throw new BadRequestException(e.Code, [.. e.Args]);
        }
    }
}
