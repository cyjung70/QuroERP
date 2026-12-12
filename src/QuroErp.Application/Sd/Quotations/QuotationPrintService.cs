using System.Globalization;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Sd.Quotations;
using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Application.Sd.Quotations;

/// <summary>
/// What the quotation form prints (SD-BR-659, print-documents.md): the stored quotation as read by the API (amounts are not computed
/// again), the company head, bill-to and ship-to, and the decimals of amounts (document currency), unit prices (currency country × SD)
/// and quantities (SD), as on the sales order form.
/// </summary>
public sealed record QuotationPrint(
    PrintCompany Company, SalesOrderPrintParty BillTo, SalesOrderPrintParty ShipTo, QuotationDto Quotation, int AmountDecimals, int PriceDecimals,
    int QtyDecimals);

/// <summary>Renders the quotation form as PDF (Infrastructure: HTML template).</summary>
public interface IQuotationDocument
{
    Task<byte[]> QuotationPdfAsync(QuotationPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>The quotation form PDF (SD-BR-659). Language and paper follow the sales order form.</summary>
public sealed class QuotationPrintService(
    QuotationService quotations,
    ICustomerRepository customers,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IQuotationDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <exception cref="Common.NotFoundException">Common-E-006.</exception>
    public async Task<PrintFile> QuotationPdfAsync(long id, CultureInfo culture, CancellationToken cancellationToken)
    {
        var quotation = await quotations.GetAsync(id, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var company = await companies.FindAsync(forUpdate: false, companyContext.CompanyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyContext.CompanyId, tx, cancellationToken);
        var customer = await customers.FindAsync(quotation.CustomerId, forUpdate: false, companyContext.CompanyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyContext.CompanyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, tx, cancellationToken);
        var countryDecimals = await localization.FindCountryDecimalsAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var country = place?.CountryCode ?? CountryProfiles.Us;
        var policy = new DecimalPolicy(
            country,
            settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))),
            countryDecimals.Select(d => new CountryDecimal(d.CountryCode, d.Module, d.UnitPriceDecimals)),
            currencies.ToDictionary(c => c.CurrencyCode, c => c.CountryCode));
        var c = customer?.Fields;
        var print = new QuotationPrint(
            new PrintCompany(
                company?.Name ?? string.Empty, Lines(company?.Billto), company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            new SalesOrderPrintParty(
                quotation.CustomerName ?? string.Empty, c is null ? [] : Address(c.Addr1, c.Addr2, Join(c.City, c.State, c.ZipCode), c.Country),
                c?.Phone1),
            new SalesOrderPrintParty(
                quotation.ShipName ?? quotation.CustomerName ?? string.Empty,
                Address(quotation.ShipAddr1, quotation.ShipAddr2, Join(quotation.ShipCity, quotation.ShipState, quotation.ShipZipCode), quotation.ShipCountry),
                quotation.ShipPhone),
            quotation,
            currencies.FirstOrDefault(x => x.CurrencyCode == quotation.CurrencyCode)?.Decimals ?? 2,
            policy.UnitPriceDecimalsOf(DecimalModule.Sd, quotation.CurrencyCode),
            policy.SettingOf(DecimalModule.Sd).QtyDecimals);
        var pdf = await document.QuotationPdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken);
        return new PrintFile(pdf, quotation.QuotationNo + ".pdf", SalesOrderPrintService.PdfType);
    }

    private static IReadOnlyList<string> Address(params string?[] lines) =>
        [.. lines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l!.Trim())];

    private static IReadOnlyList<string> Lines(string? text) =>
        string.IsNullOrWhiteSpace(text) ? [] : [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];

    private static string? Join(params string?[] parts) =>
        string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim())) is { Length: > 0 } s ? s : null;
}
