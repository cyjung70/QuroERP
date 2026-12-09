using System.Globalization;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>A search condition printed above the rows: a print resource key and its value.</summary>
public sealed record SalesAnalysisCondition(string LabelKey, string? Value);

/// <summary>A column of the printed table: its print resource key, and for a number column the decimals (null: each cell's own).</summary>
public sealed record SalesAnalysisColumn(string LabelKey, bool Number = false, int? Decimals = null);

/// <summary>A number cell with the decimals it prints with.</summary>
public sealed record SalesAnalysisNumber(decimal Value, int Decimals);

/// <summary>A text cell that is a print resource key (for example the document type), printed in the user's language.</summary>
public sealed record SalesAnalysisText(string Key);

/// <summary>A printed row. A cell is a string, a <see cref="SalesAnalysisNumber"/>, a <see cref="SalesAnalysisText"/> or null.</summary>
public sealed record SalesAnalysisRow(IReadOnlyList<object?> Cells, bool Subtotal = false);

/// <summary>
/// What a sales analysis view prints: the company head, the view's title, the conditions, and the same rows as the screen with
/// the view's columns and total row (SD-BR-952 to SD-BR-959, SD-BR-965).
/// </summary>
public sealed record SalesAnalysisPrint(
    PrintCompany Company, string TitleKey, IReadOnlyList<SalesAnalysisCondition> Conditions, IReadOnlyList<SalesAnalysisColumn> Columns,
    IReadOnlyList<SalesAnalysisRow> Rows, SalesAnalysisRow? Total);

/// <summary>Renders a sales analysis view (Infrastructure: HTML template → PDF, one XLSX sheet).</summary>
public interface ISalesAnalysisDocument
{
    Task<byte[]> PdfAsync(SalesAnalysisPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);

    byte[] Excel(SalesAnalysisPrint print, CultureInfo culture);
}

/// <summary>A sales analysis view as PDF or XLSX with the same rows as the screen (reports.md, SD-BR-969).</summary>
public sealed class SalesAnalysisPrintService(
    SalesAnalysisService report,
    ISalesAnalysisRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    ISalesAnalysisDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    private const string P = "Print.SalesAnalysis.";

    /// <summary>The file name of each view, without the extension.</summary>
    public static string FileNameOf(SalesAnalysisView view) => view switch
    {
        SalesAnalysisView.Customer => "sales-by-customer",
        SalesAnalysisView.CustomerDetail => "sales-by-customer-detail",
        SalesAnalysisView.Item => "sales-by-item",
        SalesAnalysisView.Item2 => "sales-by-item-2",
        SalesAnalysisView.ItemCustomer => "sales-by-item-customer",
        SalesAnalysisView.ItemDetail => "sales-by-item-detail",
        SalesAnalysisView.Rep => "sales-by-rep",
        SalesAnalysisView.RepDetail => "sales-by-rep-detail",
        _ => "sales-by-class",
    };

    public async Task<PrintFile> RenderAsync(
        SalesAnalysisView view, SalesAnalysisQuery query, bool pdf, CultureInfo culture, CancellationToken cancellationToken)
    {
        // The rows first: a missing required condition is a 400 before anything else is read
        var filter = report.FilterOf(view, query);
        var table = await TableAsync(view, query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyId, tx, cancellationToken);
        var countryDecimals = await localization.FindCountryDecimalsAsync(tx, cancellationToken);
        var customers = filter.CustomerIds is { Count: > 0 } ids ? await repository.FindCustomerNamesAsync(ids, companyId, tx, cancellationToken) : [];
        var itemCd = filter.ItemId is { } itemId ? await repository.FindItemCodeAsync(itemId, companyId, tx, cancellationToken) : null;
        await uow.CommitAsync(cancellationToken);

        var policy = new DecimalPolicy(
            place?.CountryCode ?? CountryProfiles.Us,
            settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))),
            countryDecimals.Select(c => new CountryDecimal(c.CountryCode, c.Module, c.UnitPriceDecimals)),
            currencies.ToDictionary(c => c.CurrencyCode, c => c.CountryCode, StringComparer.Ordinal));
        var baseCurrency = place?.BaseCurrencyCode ?? "USD";
        var decimals = new Decimals(
            Qty(policy), currencies.FirstOrDefault(c => c.CurrencyCode == baseCurrency)?.Decimals ?? 2, c => PriceDecimals(policy, c));

        var (columns, rows, total) = table(decimals, culture);
        var print = new SalesAnalysisPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            P + "Title." + view, Conditions(view, query, filter, customers, itemCd, culture), columns, rows, total);
        var name = FileNameOf(view);
        return pdf
            ? new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), name + ".pdf",
                PurchaseOrderPrintService.PdfType)
            : new PrintFile(document.Excel(print, culture), name + ".xlsx", PurchaseOrderPrintService.XlsxType);
    }

    // The printed conditions of the view: only the ones it reads, and only when set
    private List<SalesAnalysisCondition> Conditions(
        SalesAnalysisView view, SalesAnalysisQuery query, SalesLineFilter filter, IReadOnlyList<string> customers, string? itemCd,
        CultureInfo culture)
    {
        var (from, to) = report.PeriodOf(view, query);
        List<SalesAnalysisCondition> conditions =
        [
            view == SalesAnalysisView.Class
                ? new(P + "Year", from.Year.ToString(CultureInfo.InvariantCulture))
                : new(P + "Period", $"{from.ToString("d", culture)} ~ {to.ToString("d", culture)}"),
            new(P + "CName", filter.CNamePrefix),
            new(P + "Customers", customers.Count == 0 ? null : string.Join(", ", customers)),
            new(P + "ItemType", filter.ItemType),
            new(P + "ItemClass", filter.ItemClass),
            new(P + "ValidFlag", filter.Valid),
            new(P + "ItemCd", filter.ItemCdPrefix ?? itemCd),
        ];
        return [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))];
    }

    private sealed record Decimals(int Qty, int Amount, Func<string, int> Price);

    private delegate (IReadOnlyList<SalesAnalysisColumn>, IReadOnlyList<SalesAnalysisRow>, SalesAnalysisRow?) Table(Decimals d, CultureInfo culture);

    // The rows of the view as the screen gets them, and how they print: the legacy report's columns, order and total row
    private async Task<Table> TableAsync(SalesAnalysisView view, SalesAnalysisQuery query, CancellationToken cancellationToken)
    {
        switch (view)
        {
            case SalesAnalysisView.Customer:
                var customer = await report.CustomerAsync(query, cancellationToken);
                return (d, _) => (
                    [Text("CName"), Amount("Amount", d), Text("Type"), Text("Rep")],
                    [.. customer.Select(r => Row(r.CName, N(r.Amount, d.Amount), TypeText(r.Type), r.Rep))],
                    Total(customer.Count, null, N(customer.Sum(r => r.Amount), d.Amount), null, null));
            case SalesAnalysisView.CustomerDetail:
                var customerDetail = await report.CustomerDetailAsync(query, cancellationToken);
                return (d, c) => (
                    [Text("CName"), Text("DnDt"), Text("DnNo"), Text("Type"), Amount("Amount", d), Amount("RunningAmt", d)],
                    [.. customerDetail.Select(r => Row(
                        r.CName, r.DnDt.ToString("d", c), r.DnNo, TypeText(r.Type), N(r.Amount, d.Amount), N(r.RunningAmt, d.Amount)))],
                    Total(customerDetail.Count, null, null, null, null, N(customerDetail.Sum(r => r.Amount), d.Amount), null));
            case SalesAnalysisView.Item:
                var item = await report.ItemAsync(query, cancellationToken);
                return (d, _) => (
                    [Text("ItemClass"), Qty("SoQty", d), Amount("SoAmt", d), Qty("SalesQty", d), Amount("SalesAmt", d), Qty("DiffQty", d),
                        Amount("DiffAmt", d)],
                    [.. item.Select(r => Row(
                        ClassText(r.ItemClass), N(r.SoQty, d.Qty), N(r.SoAmt, d.Amount), N(r.SalesQty, d.Qty), N(r.SalesAmt, d.Amount),
                        N(r.DiffQty, d.Qty), N(r.DiffAmt, d.Amount)))],
                    Total(item.Count, null, N(item.Sum(r => r.SoQty), d.Qty), N(item.Sum(r => r.SoAmt), d.Amount), N(item.Sum(r => r.SalesQty), d.Qty),
                        N(item.Sum(r => r.SalesAmt), d.Amount), N(item.Sum(r => r.DiffQty), d.Qty), N(item.Sum(r => r.DiffAmt), d.Amount)));
            case SalesAnalysisView.Item2:
                var item2 = await report.Item2Async(query, cancellationToken);
                return (d, _) => (
                    [Text("ItemClass"), Text("Inactive"), Text("ItemCd"), Text("ItemName"), Qty("OnhandQty", d), Qty("SalesQty", d),
                        Amount("SalesAmt", d)],
                    [.. item2.Select(r => Row(
                        ClassText(r.ItemClass), r.Inactive ? new SalesAnalysisText(P + "InactiveMark") : null, r.ItemCd, r.ItemName,
                        N(r.OnhandQty, d.Qty), N(r.SalesQty, d.Qty), N(r.SalesAmt, d.Amount)))],
                    Total(item2.Count, null, null, null, null, null, N(item2.Sum(r => r.SalesQty), d.Qty), N(item2.Sum(r => r.SalesAmt), d.Amount)));
            case SalesAnalysisView.ItemCustomer:
                var itemCustomer = await report.ItemCustomerAsync(query, cancellationToken);
                return (d, c) => (
                    [Text("ItemClass"), Text("ItemCd"), Text("ItemName"), Qty("Qty", d), Amount("Amount", d), Text("CName"), Text("DnDt"),
                        Text("DnNo")],
                    [.. itemCustomer.Select(r => Row(
                        ClassText(r.ItemClass), r.ItemCd, r.ItemName, N(r.Qty, d.Qty), N(r.Amount, d.Amount), r.CName, r.DnDt.ToString("d", c),
                        r.DnNo))],
                    Total(itemCustomer.Count, null, null, null, N(itemCustomer.Sum(r => r.Qty), d.Qty), N(itemCustomer.Sum(r => r.Amount), d.Amount),
                        null, null, null));
            case SalesAnalysisView.ItemDetail:
                var itemDetail = await report.ItemDetailAsync(query, cancellationToken);
                return (d, c) => (
                    [Text("ItemClass"), Text("ItemCd"), Text("DnDt"), Text("DnNo"), Text("CName"), Qty("Qty", d), new(P + "Price", Number: true),
                        Text("CurrencyCode"), Amount("Amount", d)],
                    [.. itemDetail.Select(r => Row(
                        ClassText(r.ItemClass), r.ItemCd, r.DnDt.ToString("d", c), r.DnNo, r.CName, N(r.Qty, d.Qty),
                        N(r.Price, d.Price(r.CurrencyCode)), r.CurrencyCode, N(r.Amount, d.Amount)))],
                    Total(itemDetail.Count, null, null, null, null, null, N(itemDetail.Sum(r => r.Qty), d.Qty), null, null,
                        N(itemDetail.Sum(r => r.Amount), d.Amount)));
            case SalesAnalysisView.Rep:
                var rep = await report.RepAsync(query, cancellationToken);
                return (d, _) => (
                    [Text("Rep"), Amount("Amount", d)],
                    [.. rep.Select(r => Row(RepText(r.Rep), N(r.Amount, d.Amount)))],
                    Total(rep.Count, null, N(rep.Sum(r => r.Amount), d.Amount)));
            case SalesAnalysisView.RepDetail:
                var repDetail = await report.RepDetailAsync(query, cancellationToken);
                var documents = repDetail.Where(r => !r.Subtotal).ToList();
                return (d, c) => (
                    [Text("Rep"), Text("CName"), Text("DnNo"), Text("DnDt"), Amount("Amount", d)],
                    [.. repDetail.Select(r => r.Subtotal
                        ? new SalesAnalysisRow([RepText(r.Rep), new SalesAnalysisText(P + "Subtotal"), null, null, N(r.Amount, d.Amount)], Subtotal: true)
                        : Row(RepText(r.Rep), r.CName, r.DnNo, r.DnDt?.ToString("d", c), N(r.Amount, d.Amount)))],
                    Total(documents.Count, null, null, null, null, N(documents.Sum(r => r.Amount), d.Amount)));
            default:
                var byClass = await report.ClassAsync(query, cancellationToken);
                return (d, _) => (
                    [Text("ItemClass"), Amount("TotalSales", d), Amount("TotalCredit", d), Amount("TotalActual", d),
                        .. Enumerable.Range(1, 12).SelectMany(m => new[] { Amount($"Month{m}.Sales", d), Amount($"Month{m}.Credit", d) })],
                    [.. byClass.Select(r => Row(
                        [ClassText(r.ItemClass), N(r.TotalSales, d.Amount), N(r.TotalCredit, d.Amount), N(r.TotalActual, d.Amount),
                            .. Enumerable.Range(0, 12).SelectMany(m => new object?[] { N(r.Sales[m], d.Amount), N(r.Credit[m], d.Amount) })]))],
                    Total(byClass.Count,
                    [
                        null, N(byClass.Sum(r => r.TotalSales), d.Amount), N(byClass.Sum(r => r.TotalCredit), d.Amount),
                        N(byClass.Sum(r => r.TotalActual), d.Amount),
                        .. Enumerable.Range(0, 12).SelectMany(m => new object?[]
                            { N(byClass.Sum(r => r.Sales[m]), d.Amount), N(byClass.Sum(r => r.Credit[m]), d.Amount) }),
                    ]));
        }
    }

    private static SalesAnalysisColumn Text(string key) => new(P + key);

    private static SalesAnalysisColumn Qty(string key, Decimals d) => new(P + key, Number: true, d.Qty);

    private static SalesAnalysisColumn Amount(string key, Decimals d) => new(P + key, Number: true, d.Amount);

    private static SalesAnalysisNumber N(decimal value, int decimals) => new(decimal.Round(value, decimals, MidpointRounding.AwayFromZero), decimals);

    private static SalesAnalysisRow Row(params object?[] cells) => new(cells);

    // The total row: "Total" in the first cell; no total row without rows
    private static SalesAnalysisRow? Total(int count, params object?[] cells) =>
        count == 0 ? null : new SalesAnalysisRow([new SalesAnalysisText(P + "Total"), .. cells.Skip(1)], Subtotal: true);

    private static SalesAnalysisText TypeText(string type) =>
        new(type == SalesLine.CreditMemoType ? P + "Type.CM" : P + "Type.IV");

    private static object RepText(string? rep) => rep is null ? new SalesAnalysisText(P + "NoRep") : rep;

    private static object ClassText(string? itemClass) => itemClass is null ? new SalesAnalysisText(P + "NoClass") : itemClass;

    // A company without its own setting prints the default qty decimals
    private static int Qty(DecimalPolicy policy)
    {
        try
        {
            return policy.SettingOf(DecimalModule.Sd).QtyDecimals;
        }
        catch (Domain.Common.DomainException)
        {
            return 2;
        }
    }

    private static int PriceDecimals(DecimalPolicy policy, string currencyCode)
    {
        try
        {
            return policy.UnitPriceDecimalsOf(DecimalModule.Sd, currencyCode);
        }
        catch (Domain.Common.DomainException)
        {
            return 2;
        }
    }
}
