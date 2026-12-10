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
public sealed record InventoryStatementCondition(string LabelKey, string? Value);

/// <summary>
/// What the inventory statement prints: the company head, summary or detail, the conditions, the rows exactly as the screen gets
/// them, the MM qty decimals and the base currency's amount decimals.
/// </summary>
public sealed record InventoryStatementPrint(
    PrintCompany Company, bool Detail, IReadOnlyList<InventoryStatementCondition> Conditions, IReadOnlyList<InventoryStatementRowDto> Rows,
    int QtyDecimals, int AmountDecimals);

/// <summary>Renders the inventory statement (Infrastructure: HTML template → PDF, one XLSX sheet).</summary>
public interface IInventoryStatementDocument
{
    Task<byte[]> PdfAsync(InventoryStatementPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);

    byte[] Excel(InventoryStatementPrint print, CultureInfo culture);
}

/// <summary>Inventory statement and its detail as PDF or XLSX with the same rows as the screen (reports.md).</summary>
public sealed class InventoryStatementPrintService(
    InventoryStatementService statement,
    IInventoryStatementRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IInventoryStatementDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <exception cref="QuroErp.Application.Common.BadRequestException">
    /// The checks of <see cref="InventoryStatementService.DetailAsync"/>.
    /// </exception>
    public async Task<PrintFile> RenderAsync(
        InventoryStatementQuery query, bool detail, bool pdf, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = detail ? await statement.DetailAsync(query, cancellationToken) : await statement.SummaryAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var company = await companies.FindAsync(forUpdate: false, companyContext.CompanyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyContext.CompanyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyContext.CompanyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, tx, cancellationToken);
        var warehouse = query.WarehouseId is { } warehouseId
            ? await repository.FindWarehouseCodeAsync(warehouseId, companyContext.CompanyId, tx, cancellationToken)
            : null;
        await uow.CommitAsync(cancellationToken);

        var policy = new DecimalPolicy(
            place?.CountryCode ?? CountryProfiles.Us,
            settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))), [],
            new Dictionary<string, string?>());
        var baseCurrency = place?.BaseCurrencyCode ?? "USD";
        List<InventoryStatementCondition> conditions =
        [
            new("Print.InventoryStatement.CurDt", statement.ReportDateOf(query).ToString("d", culture)),
            new("Print.InventoryStatement.ItemType", query.ItemType?.Trim()),
            new("Print.InventoryStatement.ItemClass", query.ItemClass?.Trim()),
            new("Print.InventoryStatement.Warehouse", warehouse),
        ];
        if (detail && !string.IsNullOrWhiteSpace(query.ItemCd))
        {
            conditions.Add(new("Print.InventoryStatement.ItemCd", query.ItemCd.Trim().ToUpperInvariant()));
        }
        var print = new InventoryStatementPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            detail, [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], rows,
            policy.SettingOf(DecimalModule.Mm).QtyDecimals,
            currencies.FirstOrDefault(c => c.CurrencyCode == baseCurrency)?.Decimals ?? 2);
        var name = detail ? "inventory-statement-detail" : "inventory-statement";
        return pdf
            ? new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), name + ".pdf",
                PurchaseOrderPrintService.PdfType)
            : new PrintFile(document.Excel(print, culture), name + ".xlsx", PurchaseOrderPrintService.XlsxType);
    }
}
