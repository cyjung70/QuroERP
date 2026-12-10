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
public sealed record ItemTransactionCondition(string LabelKey, string? Value);

/// <summary>
/// What the item transaction report prints: the company head, the conditions, the rows exactly as the screen gets them, the MM
/// qty decimals, the base currency and the decimals of each currency (a row without a currency is in the base currency).
/// </summary>
public sealed record ItemTransactionPrint(
    PrintCompany Company, IReadOnlyList<ItemTransactionCondition> Conditions, IReadOnlyList<ItemTransactionRowDto> Rows, int QtyDecimals,
    string BaseCurrencyCode, IReadOnlyDictionary<string, int> CurrencyDecimals)
{
    /// <summary>The currency of a row: its own, or the base currency.</summary>
    public string CurrencyOf(ItemTransactionRowDto row) => row.CurrencyCode ?? BaseCurrencyCode;

    /// <summary>The amount decimals of a row's currency (2 when the currency is unknown).</summary>
    public int AmountDecimalsOf(ItemTransactionRowDto row) => CurrencyDecimals.TryGetValue(CurrencyOf(row), out var d) ? d : 2;
}

/// <summary>Renders the item transaction report (Infrastructure: HTML template → PDF).</summary>
public interface IItemTransactionDocument
{
    Task<byte[]> PdfAsync(ItemTransactionPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>Item transaction report as PDF with the same rows as the screen (MM-UC-025, reports.md).</summary>
public sealed class ItemTransactionPrintService(
    ItemTransactionService transactions,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IItemTransactionDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public const string FileName = "item-transactions.pdf";

    /// <exception cref="QuroErp.Application.Common.BadRequestException">The checks of <see cref="ItemTransactionService.RowsAsync"/>.</exception>
    public async Task<PrintFile> RenderAsync(ItemTransactionQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var (item, period, rows) = await transactions.LoadAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var company = await companies.FindAsync(forUpdate: false, companyContext.CompanyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyContext.CompanyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyContext.CompanyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var policy = new DecimalPolicy(
            place?.CountryCode ?? CountryProfiles.Us,
            settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))), [],
            new Dictionary<string, string?>());
        ItemTransactionCondition[] conditions =
        [
            new("Print.ItemTransaction.Item",
                item is null ? query.ItemId?.ToString(CultureInfo.InvariantCulture) : $"{item.ItemCd} {item.ItemName}".Trim()),
            new("Print.ItemTransaction.Period", $"{period.From.ToString("d", culture)} ~ {period.To.ToString("d", culture)}"),
        ];
        var print = new ItemTransactionPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            conditions, rows, policy.SettingOf(DecimalModule.Mm).QtyDecimals, place?.BaseCurrencyCode ?? "USD",
            currencies.GroupBy(c => c.CurrencyCode).ToDictionary(g => g.Key, g => g.First().Decimals));
        return new PrintFile(
            await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), FileName,
            PurchaseOrderPrintService.PdfType);
    }
}
