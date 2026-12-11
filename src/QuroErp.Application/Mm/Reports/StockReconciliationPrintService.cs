using System.Globalization;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Application.Mm.Reports;

/// <summary>
/// What the stock reconciliation prints: the company head, the conditions (print resource key and value), whether only the rows
/// with a difference were asked for, the rows exactly as the screen gets them and the MM qty decimals.
/// </summary>
public sealed record StockReconciliationPrint(
    PrintCompany Company, IReadOnlyList<InventoryStatementCondition> Conditions, bool OnlyDifferences,
    IReadOnlyList<StockReconciliationRowDto> Rows, int QtyDecimals);

/// <summary>Renders the stock reconciliation (Infrastructure: HTML template → PDF).</summary>
public interface IStockReconciliationDocument
{
    Task<byte[]> PdfAsync(StockReconciliationPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>The stock reconciliation as PDF with the same rows as the screen (reports.md).</summary>
public sealed class StockReconciliationPrintService(
    StockReconciliationService reconciliation,
    IStockReconciliationRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IStockReconciliationDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public const string FileName = "stock-reconciliation.pdf";

    public async Task<PrintFile> RenderAsync(StockReconciliationQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = await reconciliation.SearchAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var company = await companies.FindAsync(forUpdate: false, companyContext.CompanyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyContext.CompanyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyContext.CompanyId, tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, tx, cancellationToken);
        var warehouse = query.WarehouseId is { } warehouseId
            ? await repository.FindWarehouseCodeAsync(warehouseId, companyContext.CompanyId, tx, cancellationToken)
            : null;
        var item = query.ItemId is { } itemId
            ? await repository.FindItemCodeAsync(itemId, companyContext.CompanyId, tx, cancellationToken)
            : null;
        await uow.CommitAsync(cancellationToken);

        var policy = new DecimalPolicy(
            place?.CountryCode ?? CountryProfiles.Us,
            settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))), [],
            new Dictionary<string, string?>());
        List<InventoryStatementCondition> conditions =
        [
            new("Print.StockReconciliation.Warehouse", warehouse),
            new("Print.StockReconciliation.Item", item),
        ];
        var print = new StockReconciliationPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], query.OnlyDifferences, rows,
            policy.SettingOf(DecimalModule.Mm).QtyDecimals);
        return new PrintFile(
            await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), FileName,
            PurchaseOrderPrintService.PdfType);
    }
}
