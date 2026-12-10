using System.Data;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Domain.Bc.Items;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Codes;

namespace QuroErp.Application.Bc.Items;

/// <summary>
/// Item upload (BC-UC-025, MM-BR-826~828): registers many new items from one CSV file with the checks of a new item on the item
/// screen. One wrong row and nothing is saved.
/// </summary>
public sealed class ItemUploadService(
    IItemRepository items, ICodeValidator codes, IUnitOfWorkFactory unitOfWork, IBusinessClock clock, ICompanyContext companyContext)
{
    // Code fields in the order the item screen checks them
    private static readonly (string Column, string Major, Func<ItemFields, string?> Value)[] CodeFields =
    [
        (nameof(ItemFields.ItemType), CodeMajors.ItemType, f => f.ItemType),
        (nameof(ItemFields.Unit), CodeMajors.Unit, f => f.Unit),
        (nameof(ItemFields.ItemClass), CodeMajors.ItemClass, f => f.ItemClass),
        (nameof(ItemFields.ValidFlag), CodeMajors.ValidFlag, f => f.ValidFlag),
        (nameof(ItemFields.ItemGrade), CodeMajors.Grade, f => f.ItemGrade),
    ];

    /// <summary>The heading-only file to fill in (MM-BR-826).</summary>
    public static byte[] Template() => ItemUploadFile.TemplateBytes;

    /// <summary>Checks the file and saves nothing (MM-BR-828).</summary>
    /// <param name="content">The file, or null when none was sent.</param>
    /// <param name="length">The file size; checked before the file is read.</param>
    /// <exception cref="BadRequestException">MM-E-826 for a file error (MM-BR-826).</exception>
    public async Task<ItemUploadCheckDto> ValidateAsync(Stream? content, long length, CancellationToken cancellationToken)
    {
        var (rowCount, rows, errors) = await CheckFileAsync(content, length, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        errors.AddRange(await CheckStoredAsync(rows, uow.Transaction, cancellationToken));
        await uow.CommitAsync(cancellationToken);
        return ToDto(rowCount, errors);
    }

    /// <summary>
    /// Checks the file again and, only when no row is wrong, registers every row in one transaction (MM-BR-828). Items with lot
    /// management start it today (MM-BR-351).
    /// </summary>
    /// <exception cref="BadRequestException">MM-E-826 for a file error (MM-BR-826).</exception>
    /// <exception cref="RowErrorsException">MM-E-828 with the error rows; nothing is saved.</exception>
    public async Task<ItemUploadResultDto> SaveAsync(Stream? content, long length, string createdBy, CancellationToken cancellationToken)
    {
        var (rowCount, rows, errors) = await CheckFileAsync(content, length, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        errors.AddRange(await CheckStoredAsync(rows, uow.Transaction, cancellationToken));
        if (errors.Count > 0)
        {
            var dto = ToDto(rowCount, errors);
            throw new RowErrorsException(ItemUploadFile.ErrorRowsCode, dto.Errors, dto.Errors.Count);
        }
        foreach (var row in rows)
        {
            if (row.Item.LotManaged)
            {
                row.Item.StartLotManagement(clock.Today());
            }
            await items.InsertAsync(row.Item, createdBy, companyContext.CompanyId, uow.Transaction, cancellationToken);
        }
        await uow.CommitAsync(cancellationToken);
        return new ItemUploadResultDto(rows.Count);
    }

    // MM-BR-826, MM-BR-827: the file, each row as a new item, code values, and rows repeating an earlier row's code or barcode
    private async Task<(int RowCount, List<ItemUploadRow> Rows, List<ItemUploadError> Errors)> CheckFileAsync(
        Stream? content, long length, CancellationToken cancellationToken)
    {
        if (content is null)
        {
            throw new BadRequestException(ItemUploadFile.FileCode, ItemUploadRoutes.FormField);
        }
        if (length > ItemUploadFile.MaxBytes)
        {
            throw new BadRequestException(ItemUploadFile.FileCode, ItemUploadFile.MaxBytes);
        }
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        ItemUploadCheck check;
        try
        {
            check = ItemUploadFile.Check(ItemUploadFile.Decode(buffer.ToArray()));
        }
        catch (DomainException e) when (e.Code == ItemUploadFile.FileCode)
        {
            throw new BadRequestException(e.Code, [.. e.Args]);
        }

        var errors = check.Errors.ToList();
        var rows = new List<ItemUploadRow>(check.Rows.Count);
        var known = new Dictionary<(string Major, string Value), bool>();
        foreach (var row in check.Rows)
        {
            if (await FirstInvalidCodeAsync(row, known, cancellationToken) is { } error)
            {
                errors.Add(error);
            }
            else
            {
                rows.Add(row);
            }
        }
        var duplicates = ItemUploadFile.FindDuplicates(rows);
        errors.AddRange(duplicates);
        var duplicateRows = duplicates.Select(d => d.Row).ToHashSet();
        rows.RemoveAll(r => duplicateRows.Contains(r.Row));
        return (check.RowCount, rows, errors);
    }

    // Each distinct code value is looked up once
    private async Task<ItemUploadError?> FirstInvalidCodeAsync(
        ItemUploadRow row, Dictionary<(string, string), bool> known, CancellationToken cancellationToken)
    {
        foreach (var (column, major, value) in CodeFields)
        {
            if (value(row.Item.Fields) is not { } code)
            {
                continue;
            }
            if (!known.TryGetValue((major, code), out var valid))
            {
                try
                {
                    await codes.EnsureValidAsync(major, code, cancellationToken);
                    valid = true;
                }
                catch (DomainException e) when (e.Code == CodeMessages.InvalidCode)
                {
                    valid = false;
                }
                known[(major, code)] = valid;
            }
            if (!valid)
            {
                return new ItemUploadError(row.Row, column, row.Values.GetValueOrDefault(column), CodeMessages.InvalidCode);
            }
        }
        return null;
    }

    // MM-BR-827, MM-BR-817: item codes and barcodes other items of the company already have. Removes the rows it reports
    private async Task<List<ItemUploadError>> CheckStoredAsync(
        List<ItemUploadRow> rows, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var errors = new List<ItemUploadError>();
        if (rows.Count == 0)
        {
            return errors;
        }
        var used = (await items.FindExistingCodesAsync(rows.Select(r => r.Item.ItemCd).ToList(), companyContext.CompanyId, transaction, cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        var barcodes = rows.Select(r => r.Item.Fields.UpcCode).OfType<string>().ToList();
        var owned = barcodes.Count == 0
            ? []
            : (await items.FindBarcodeOwnersAsync(barcodes, [], companyContext.CompanyId, transaction, cancellationToken))
                .Select(o => o.UpcCode).ToHashSet(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (used.Contains(row.Item.ItemCd))
            {
                errors.Add(new ItemUploadError(row.Row, "ItemCd", row.Item.ItemCd, Item.InvalidCodeCode));
            }
            else if (row.Item.Fields.UpcCode is { } upc && owned.Contains(upc))
            {
                errors.Add(new ItemUploadError(row.Row, nameof(ItemFields.UpcCode), upc, ItemBarcode.DuplicateCode));
            }
        }
        var errorRows = errors.Select(e => e.Row).ToHashSet();
        rows.RemoveAll(r => errorRows.Contains(r.Row));
        return errors;
    }

    private static ItemUploadCheckDto ToDto(int rowCount, List<ItemUploadError> errors) => new(
        rowCount,
        errors.OrderBy(e => e.Row).Select(e => new ItemUploadErrorDto(e.Row, e.Column, e.Value, e.Reason)).ToList(),
        errors.Count > 0 ? ItemUploadFile.ErrorRowsCode : null);
}
