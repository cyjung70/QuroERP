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

/// <summary>A search condition printed above the rows: a print resource key and its value.</summary>
public sealed record InventoryAgingCondition(string LabelKey, string? Value);

/// <summary>
/// What the inventory aging report prints: the company head, summary or detail, the conditions, the term days the columns are
/// titled for, the rows exactly as the screen gets them and the MM qty decimals.
/// </summary>
public sealed record InventoryAgingPrint(
    PrintCompany Company, bool Detail, IReadOnlyList<InventoryAgingCondition> Conditions, int Terms, IReadOnlyList<InventoryAgingRowDto> Rows,
    int QtyDecimals);

/// <summary>Renders the inventory aging report (Infrastructure: HTML template → PDF).</summary>
public interface IInventoryAgingDocument
{
    Task<byte[]> PdfAsync(InventoryAgingPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>Inventory aging and its detail as PDF with the same rows as the screen (reports.md).</summary>
public sealed class InventoryAgingPrintService(
    InventoryAgingService aging,
    IInventoryAgingRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IInventoryAgingDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <exception cref="QuroErp.Application.Common.BadRequestException">
    /// The checks of <see cref="InventoryAgingService.SummaryAsync"/> and <see cref="InventoryAgingService.DetailAsync"/>.
    /// </exception>
    public async Task<PrintFile> RenderAsync(InventoryAgingQuery query, bool detail, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = detail ? await aging.DetailAsync(query, cancellationToken) : await aging.SummaryAsync(query, cancellationToken);
        var terms = InventoryAgingService.TermsOf(query);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var company = await companies.FindAsync(forUpdate: false, companyContext.CompanyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyContext.CompanyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyContext.CompanyId, tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, tx, cancellationToken);
        var warehouse = query.WarehouseId is { } warehouseId
            ? await repository.FindWarehouseCodeAsync(warehouseId, companyContext.CompanyId, tx, cancellationToken)
            : null;
        await uow.CommitAsync(cancellationToken);

        var policy = new DecimalPolicy(
            place?.CountryCode ?? CountryProfiles.Us,
            settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))), [],
            new Dictionary<string, string?>());
        List<InventoryAgingCondition> conditions =
        [
            new("Print.InventoryAging.CurDt", aging.ReportDateOf(query).ToString("d", culture)),
            new("Print.InventoryAging.Terms", terms.ToString(culture)),
            new("Print.InventoryAging.Warehouse", warehouse),
        ];
        if (detail)
        {
            conditions.Add(new("Print.InventoryAging.ItemClass", query.ItemClass?.Trim()));
        }
        var print = new InventoryAgingPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            detail, [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], terms, rows,
            policy.SettingOf(DecimalModule.Mm).QtyDecimals);
        var name = detail ? "inventory-aging-detail" : "inventory-aging";
        return new PrintFile(
            await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), name + ".pdf",
            PurchaseOrderPrintService.PdfType);
    }
}
