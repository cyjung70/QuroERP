using System.Globalization;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.SalesInvoices;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Contracts.Sd.CreditMemos;
using QuroErp.Contracts.Sd.SalesInvoices;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.CreditMemos;
using QuroErp.Domain.Sd.Customers;
using QuroErp.Domain.Sd.SalesInvoices;

namespace QuroErp.Application.Sd.CreditMemos;

/// <summary>
/// What the Credit Memo prints (print-documents.md "credit-memo"): the stored Credit Memo as the API reads it, with qty and amounts
/// positive (SD-BR-201), the company head, the bill-to and the decimals of amounts (document currency), unit prices (currency
/// country × SD) and quantities (SD).
/// </summary>
public sealed record CreditMemoPrint(
    PrintCompany Company, SalesOrderPrintParty BillTo, CreditMemoDto Memo, int AmountDecimals, int PriceDecimals, int QtyDecimals);

/// <summary>Renders the Credit Memo as PDF (Infrastructure: HTML template).</summary>
public interface ICreditMemoDocument
{
    Task<byte[]> CreditMemoPdfAsync(CreditMemoPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>Credit Memo PDF and the KR amended tax invoice (print-documents.md "credit-memo", SD-BR-232).</summary>
public sealed class CreditMemoPrintService(
    CreditMemoService memos,
    ICreditMemoRepository repository,
    ICustomerRepository customers,
    ICompanyRepository companies,
    IBusinessPlaceRepository businessPlaces,
    ILocalizationRepository localization,
    ICreditMemoDocument document,
    ISalesInvoiceDocument invoiceDocument,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<PrintFile> CreditMemoPdfAsync(long id, CultureInfo culture, CancellationToken cancellationToken)
    {
        var memo = await memos.GetAsync(id, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var company = await companies.FindAsync(forUpdate: false, companyContext.CompanyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyContext.CompanyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyContext.CompanyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, tx, cancellationToken);
        var countryDecimals = await localization.FindCountryDecimalsAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var policy = new DecimalPolicy(
            place?.CountryCode ?? CountryProfiles.Us,
            settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))),
            countryDecimals.Select(d => new CountryDecimal(d.CountryCode, d.Module, d.UnitPriceDecimals)),
            currencies.ToDictionary(x => x.CurrencyCode, x => x.CountryCode));
        var print = new CreditMemoPrint(
            PrintCompany(company, logo),
            new SalesOrderPrintParty(
                memo.CustomerName ?? string.Empty, Address(memo.Addr1, memo.Addr2, Join(memo.City, memo.State, memo.ZipCode), memo.Country), null),
            memo,
            currencies.FirstOrDefault(x => x.CurrencyCode == memo.CurrencyCode)?.Decimals ?? 2,
            policy.UnitPriceDecimalsOf(DecimalModule.Sd, memo.CurrencyCode),
            policy.SettingOf(DecimalModule.Sd).QtyDecimals);
        var pdf = await document.CreditMemoPdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken);
        return new PrintFile(pdf, memo.DnNo + ".pdf", SalesInvoicePrintService.PdfType);
    }

    /// <summary>
    /// SD-BR-232: the KR amended tax invoice of a taxable Credit Memo to a business customer: supply and tax negative, with the
    /// original invoice number when a document made the Credit Memo.
    /// </summary>
    /// <exception cref="NotFoundException">Common-E-006, also for a company outside KR.</exception>
    /// <exception cref="DomainException">SD-E-134 when there is no taxable line or the customer or business place lacks its business details.</exception>
    public async Task<PrintFile> TaxInvoicePdfAsync(long id, CultureInfo culture, CancellationToken cancellationToken)
    {
        var memo = await memos.GetAsync(id, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var place = await localization.FindCompanyAsync(companyContext.CompanyId, tx, cancellationToken);
        if (place?.CountryCode != CountryProfiles.Kr)
        {
            throw new NotFoundException(CreditMemoService.NotFoundCode, id);
        }
        var row = await repository.FindAsync(id, forUpdate: false, companyContext.CompanyId, tx, cancellationToken)
            ?? throw new NotFoundException(CreditMemoService.NotFoundCode, id);
        var taxLines = await repository.FindTaxLinesAsync(id, companyContext.CompanyId, tx, cancellationToken);
        var company = await companies.FindAsync(forUpdate: false, companyContext.CompanyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyContext.CompanyId, tx, cancellationToken);
        var customer = await customers.FindAsync(memo.CustomerId, forUpdate: false, companyContext.CompanyId, tx, cancellationToken);
        var supplier = row.BusinessPlaceId is { } placeId
            ? await businessPlaces.FindAsync(placeId, forUpdate: false, companyContext.CompanyId, tx, cancellationToken)
            : null;
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var c = customer?.Fields;
        SalesInvoiceRules.EnsureTaxInvoice(memo.DnNo, taxLines.Select(t => t.TaxKind), c?.TaxPartyType, c?.BusinessRegNo, customer?.CName, c?.CeoName);
        SalesInvoiceRules.EnsureTaxInvoice(
            memo.DnNo, taxLines.Select(t => t.TaxKind), Customer.PartyBusiness, supplier?.BusinessRegNo, supplier?.BusinessPlaceName, supplier?.CeoName);
        var print = new TaxInvoicePrint(
            PrintCompany(company, logo),
            new TaxInvoiceParty(
                supplier!.BusinessRegNo, supplier.BusinessPlaceName, supplier.CeoName, Join(supplier.Addr1, supplier.Addr2, supplier.City),
                supplier.BusinessType, supplier.BusinessItem),
            new TaxInvoiceParty(c!.BusinessRegNo, customer!.CName, c.CeoName, Join(c.Addr1, c.Addr2, c.City), c.BusinessType, c.BusinessItem),
            AmendedInvoice(memo),
            currencies.FirstOrDefault(x => x.CurrencyCode == memo.CurrencyCode)?.Decimals ?? 0,
            settings.FirstOrDefault(s => s.Module == DecimalModule.Sd)?.QtyDecimals ?? 0,
            Amended: true,
            OriginalDnNo: memo.OriginalDnNo);
        var pdf = await invoiceDocument.TaxInvoicePdfAsync(print, PrintPaper.ForCountry(place.CountryCode), culture, cancellationToken);
        return new PrintFile(pdf, memo.DnNo + "-tax-invoice.pdf", SalesInvoicePrintService.PdfType);
    }

    // SD-BR-232: the tax invoice shows what the Credit Memo stores, qty, supply and tax negative
    private static SalesInvoiceDto AmendedInvoice(CreditMemoDto m)
    {
        var flip = CreditMemoRules.Flip;
        return new SalesInvoiceDto(
            m.Id, m.DnNo, m.Status, string.Empty, m.CustomerId, m.CustomerName, null, null, m.DnDt, null, 0, m.CurrencyCode, m.ExchangeRate, m.Rep,
            null, null, null, null, null, null, null, null, null, null, null, null, m.Remarks, null, flip(m.SupplyAmt), flip(m.TaxAmt),
            flip(m.TotDnAmt), flip(m.TotBaseAmt), flip(m.BalAmt), 0m, 0m, 0m, null, null,
            [.. m.Lines.Select(l => new SalesInvoiceLineDto(
                l.Id, l.Seq, l.ItemId, l.ItemCd, l.ItemName, l.Unit, 0, null, null, null, flip(l.DnQty), l.DnPrc, flip(l.DnAmt), null, 0m, l.StdPrc,
                l.TaxCodeId, flip(l.SupplyAmt), flip(l.TaxAmt), null, null, null, null, null, null, 0m, 0m, 0m))],
            [], m.UpdatedAt);
    }

    private static PrintCompany PrintCompany(CompanyDto? company, CompanyLogoRow? logo) => new(
        company?.Name ?? string.Empty, Lines(company?.Billto), company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType);

    private static IReadOnlyList<string> Address(params string?[] lines) =>
        [.. lines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l!.Trim())];

    private static IReadOnlyList<string> Lines(string? text) =>
        string.IsNullOrWhiteSpace(text) ? [] : [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];

    private static string? Join(params string?[] parts) =>
        string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim())) is { Length: > 0 } s ? s : null;
}
