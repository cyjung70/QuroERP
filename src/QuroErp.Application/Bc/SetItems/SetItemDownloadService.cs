using System.Globalization;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Contracts.Bc.SetItems;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.SetItems;

namespace QuroErp.Application.Bc.SetItems;

/// <summary>What the set item download sheet holds (SD-BR-510): the set code condition, every row and the SD qty decimals.</summary>
public sealed record SetItemDownloadPrint(string? ItemCd, IReadOnlyList<SetComponentListRowDto> Rows, int QtyDecimals);

/// <summary>Renders the set item download as one XLSX sheet (Infrastructure, reports.md "엑셀").</summary>
public interface ISetItemDownloadDocument
{
    byte[] Excel(SetItemDownloadPrint print, CultureInfo culture);
}

/// <summary>
/// Set item download (BC-UC-018, SD-BR-510): the components of every Kit and Set whose code starts with the condition, in set,
/// sequence order, a page at a time or every row as XLSX.
/// </summary>
public sealed class SetItemDownloadService(
    ISetItemRepository sets, ILocalizationRepository localization, ISetItemDownloadDocument document, IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    private const string FileName = "set-item-components.xlsx";

    /// <summary>One page of the rows and the row count of the conditions. No set matches: an empty page.</summary>
    public async Task<SetComponentListDto> SearchAsync(SetComponentSearchQuery query, CancellationToken cancellationToken)
    {
        var (offset, limit) = SetItemRules.PageOf(query.Page, query.Size, SetItemRoutes.MaxPageSize);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var (rows, total) = await sets.SearchComponentsAsync(
            new SetComponentSearch(SetItemRules.NormalizePrefix(query.ItemCd), SetItemRules.DownloadTypes, offset, limit),
            companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new SetComponentListDto(rows.Select(ToDto).ToList(), total);
    }

    /// <summary>Every row of the conditions, whatever the page (BC-UC-018 basic flow 3).</summary>
    public async Task<PrintFile> ExcelAsync(SetComponentSearchQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var prefix = SetItemRules.NormalizePrefix(query.ItemCd);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var (rows, _) = await sets.SearchComponentsAsync(
            new SetComponentSearch(prefix, SetItemRules.DownloadTypes, 0, null), companyContext.CompanyId, uow.Transaction, cancellationToken);
        var place = await localization.FindCompanyAsync(companyContext.CompanyId, uow.Transaction, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // Component qty uses the SD quantity decimals (SD-BR-503, BC-BR-423)
        var policy = new DecimalPolicy(
            place?.CountryCode ?? CountryProfiles.Us,
            settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))), [],
            new Dictionary<string, string?>());
        var print = new SetItemDownloadPrint(prefix, rows.Select(ToDto).ToList(), policy.SettingOf(DecimalModule.Sd).QtyDecimals);
        return new PrintFile(document.Excel(print, culture), FileName, PurchaseOrderPrintService.XlsxType);
    }

    private static SetComponentListRowDto ToDto(SetComponentListRow r) => new(r.SetItemCd, r.Seq, r.ItemCd, r.ItemName, r.Unit, r.Qty);
}
