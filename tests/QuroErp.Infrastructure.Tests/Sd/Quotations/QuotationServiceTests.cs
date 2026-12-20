using System.Text.RegularExpressions;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.DocumentConfirm;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.Quotations;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Sd.Quotations;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Validation;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.Quotations;

/// <summary>Own schema for quotation tests: the services commit, so their rows must not reach other test classes.</summary>
[CollectionDefinition(Name)]
public sealed class QuotationSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "QuotationSchema";
}

/// <summary>
/// QuotationService and the quotation import of SalesOrderService with the Dapper repositories on real PostgreSQL (SD-UC-053).
/// Without a company the base currency is USD and the country is US. Today is 2026-11-20; each test makes its own customer, items
/// and discount code.
/// </summary>
[Collection(QuotationSchemaDefinition.Name)]
public partial class QuotationServiceTests(AuthSchemaFixture db)
{
    private static readonly DateOnly Today = new(2026, 11, 20);
    private static readonly DateOnly QtDt = new(2026, 11, 5);
    private static readonly CancellationToken None = CancellationToken.None;

    private ExchangeRateService ExchangeRates => new(
        db.Get<IExchangeRateRepository>(), db.Get<ICurrencyRepository>(), db.Get<ILocalizationRepository>(), new FixedClock(),
        db.Get<IUnitOfWorkFactory>(), db.Company);

    private QuotationService Service => new(
        db.Get<IQuotationRepository>(), db.Get<ISalesOrderRepository>(), db.Get<ICustomerRepository>(), db.Get<ITaxRepository>(),
        new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company), db.Get<ILocalizationRepository>(), db.Get<IBusinessPlaceRepository>(),
        ExchangeRates, new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        new CodeValidator(db.Get<ICodeRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company), new FixedClock(), db.Get<IUnitOfWorkFactory>(),
        db.Company);

    private SalesOrderService Orders => new(
        db.Get<ISalesOrderRepository>(), db.Get<ICustomerRepository>(), db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company),
        db.Get<ILocalizationRepository>(), db.Get<IBusinessPlaceRepository>(), ExchangeRates,
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), new CodeValidator(db.Get<ICodeRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company),
        db.Get<IUnitOfWorkFactory>(), db.Company, db.Get<IQuotationRepository>(), new FixedClock(), db.CodeExistence(), db.Get<IDocumentConfirmRepository>());

    [DatabaseFact, Trait("Id", "SD-UT-651"), Trait("Id", "SD-UT-652"), Trait("Id", "SD-UT-653"), Trait("Id", "SD-TS-019"),
     Trait("Rule", "SD-BR-401"), Trait("Rule", "SD-BR-405"), Trait("Rule", "SD-BR-033"), Trait("Rule", "SD-BR-034")]
    public async Task Create_NumbersTheQuotation_TakesCustomerDefaults_AndComputesLikeASalesOrder()
    {
        var m = await MastersAsync();

        var qt = await Service.CreateAsync(Request(m, Line(m.Item, price: null), Line(m.Service, qty: 2m, price: null, taxCode: m.NoTax)), "kim", None);

        QtNumber().IsMatch(qt.QuotationNo).Should().BeTrue(qt.QuotationNo);
        (qt.Status, qt.ValidTo, qt.CurrencyCode, qt.ExchangeRate, qt.ShipName, qt.ShipZipCode, qt.DcStatus, qt.TaxIncluded)
            .Should().Be(("OP", QtDt.AddDays(30), "USD", 1m, "Ship " + m.Key, "75001", m.Discount, false));
        qt.Lines.Select(l => (l.Seq, l.Prc, l.DcCd, l.DcRate, l.Amt, l.TaxAmt, l.ConvertedQty, l.RemainingQty))
            .Should().Equal((1, 95m, m.Discount, -10m, 855m, 85.5m, 0m, 10m), (2, 5m, m.Discount, -10m, 9m, 0m, 0m, 2m));
        (qt.SupplyAmt, qt.TaxAmt, qt.TotAmt, qt.TotBaseAmt, qt.HasConvertedLines).Should().Be((864m, 85.5m, 949.5m, 949.5m, false));
        (await Service.SearchAsync(new(qt.QuotationNo[..6], m.Customer, "OP", QtDt, QtDt), None))
            .Should().ContainSingle(s => s.Id == qt.Id && s.CustomerName == "Customer " + m.Key && s.TotAmt == 949.5m);
        // No stock moves (SD-BR-651)
        (await QueryAsync<long>("SELECT count(*) FROM mm_goods_movement WHERE item_id = @Item", new { m.Item })).Should().Equal(0L);
    }

    [DatabaseFact, Trait("Id", "SD-UT-653"), Trait("Rule", "SD-BR-653")]
    public async Task ValidToBeforeTheQuotationDate_IsSdE653_AndSavesNothing()
    {
        var m = await MastersAsync();

        var act = () => Service.CreateAsync(Request(m, Line(m.Item)) with { ValidTo = QtDt.AddDays(-1) }, "kim", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("SD-E-653");
        (await Service.SearchAsync(new(null, m.Customer, null, null, null), None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "SD-UC-053-T01"), Trait("Id", "SD-UT-657"), Trait("Id", "SD-UT-658"), Trait("Id", "SD-UT-654"),
     Trait("Rule", "SD-BR-657"), Trait("Rule", "SD-BR-658"), Trait("Rule", "SD-BR-654")]
    public async Task TwoSplitConversions_TakeTheQuotationPrice_ThenTheQuotationIsConverted()
    {
        var m = await MastersAsync();
        // 120 differs from the standard (100) and the level price (95): the order does not ask to save it in the level (SD-BR-010)
        var qt = await Service.CreateAsync(Request(m, Line(m.Item, qty: 10m, price: 120m)), "kim", None);
        var line = qt.Lines.Single();

        var open = await Orders.GetOpenQuotationLinesAsync(new(m.Customer, "usd"), None);
        var first = await Orders.CreateAsync(Order(m, Take(line, 4m, price: 1m, dcCd: "")), "kim", None);
        var afterFirst = await Service.GetAsync(qt.Id, None);
        var second = await Orders.CreateAsync(Order(m, Take(line, 6m)), "kim", None);
        var converted = await Service.GetAsync(qt.Id, None);

        open.Should().ContainSingle(o => o.QuotationLineId == line.Id).Which
            .Should().Match<OpenQuotationLineDto>(o => o.RemainingQty == 10m && o.Prc == 120m && o.DcCd == m.Discount && o.TaxCodeId == m.Vat10);
        first.Lines.Single().Should().Match<SalesOrderLineDto>(l =>
            l.QuotationLineId == line.Id && l.SoPrc == 120m && l.DcCd == m.Discount && l.DcRate == -10m && l.SoAmt == 432m && l.TaxCodeId == m.Vat10);
        (afterFirst.Status, afterFirst.Lines.Single().ConvertedQty, afterFirst.Lines.Single().RemainingQty, afterFirst.HasConvertedLines)
            .Should().Be(("OP", 4m, 6m, true));
        second.Lines.Single().SoQty.Should().Be(6m);
        (converted.Status, converted.Lines.Single().ConvertedQty).Should().Be(("CV", 10m));
        (await Orders.GetOpenQuotationLinesAsync(new(m.Customer, "USD"), None)).Should().NotContain(o => o.QuotationId == qt.Id);
        (await Service.SearchAsync(new(null, m.Customer, "CV", null, null), None)).Should().ContainSingle(s => s.Id == qt.Id);
    }

    [DatabaseFact, Trait("Id", "BC-UT-602"), Trait("Rule", "BC-BR-602")]
    public async Task DraftOrder_TakesNoQuotationQty_UntilItIsConfirmed()
    {
        var m = await MastersAsync();
        var qt = await Service.CreateAsync(Request(m, Line(m.Item, qty: 10m)), "kim", None);
        var line = qt.Lines.Single();

        var draft = await Orders.CreateAsync(Order(m, Take(line, 4m)) with { Draft = true }, "kim", None);
        var afterDraft = await Service.GetAsync(qt.Id, None);

        (draft.ConfirmStatus, draft.Lines.Single().QuotationLineId).Should().Be(("DR", (long?)line.Id));
        (afterDraft.Status, afterDraft.Lines.Single().ConvertedQty, afterDraft.Lines.Single().RemainingQty).Should().Be(("OP", 0m, 10m));
        (await Orders.GetOpenQuotationLinesAsync(new(m.Customer, "USD"), None))
            .Should().ContainSingle(o => o.QuotationLineId == line.Id).Which.RemainingQty.Should().Be(10m);
    }

    [DatabaseFact, Trait("Id", "SD-UC-053-T02"), Trait("Id", "SD-UT-657"), Trait("Id", "SD-UT-654"), Trait("Rule", "SD-BR-657")]
    public async Task ExpiredQuotation_ShowsEx_AndCannotBeTaken()
    {
        var m = await MastersAsync();
        var qt = await Service.CreateAsync(Request(m, Line(m.Item)) with { QuotationDt = new DateOnly(2026, 10, 1) }, "kim", None);
        var line = qt.Lines.Single();

        var take = () => Orders.CreateAsync(Order(m, Take(line, 1m)), "kim", None);

        (qt.ValidTo, qt.Status).Should().Be((new DateOnly(2026, 10, 31), "EX"));
        var error = (await take.Should().ThrowAsync<DomainException>()).Which;
        (error.Code, error.Args[0], error.Args[1]).Should().Be(("SD-E-657", (object)qt.QuotationNo, (object)1));
        (await Orders.GetOpenQuotationLinesAsync(new(m.Customer, "USD"), None)).Should().NotContain(o => o.QuotationId == qt.Id);
        (await Service.SearchAsync(new(null, m.Customer, "EX", null, null), None)).Should().ContainSingle(s => s.Id == qt.Id);
        (await Orders.SearchAsync(new(null, m.Customer, null, null, null), None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "SD-UT-657"), Trait("Rule", "SD-BR-657")]
    public async Task TakingMoreThanTheRemainingQty_OrForAnotherCustomer_IsSdE657()
    {
        var m = await MastersAsync();
        var other = await MastersAsync();
        var qt = await Service.CreateAsync(Request(m, Line(m.Item, qty: 5m)), "kim", None);
        var line = qt.Lines.Single();

        var tooMuch = () => Orders.CreateAsync(Order(m, Take(line, 3m), Take(line, 3m)), "kim", None);
        var otherCustomer = () => Orders.CreateAsync(Order(other, Take(line, 1m) with { ItemId = m.Item }), "kim", None);

        (await tooMuch.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("SD-E-657");
        (await otherCustomer.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("SD-E-657");
        (await Service.GetAsync(qt.Id, None)).Lines.Single().ConvertedQty.Should().Be(0m);
    }

    [DatabaseFact, Trait("Id", "SD-UC-053-T03"), Trait("Id", "SD-UT-658"), Trait("Rule", "SD-BR-658")]
    public async Task OrderLineChangesAndOrderDelete_GiveTheQuantityBack()
    {
        var m = await MastersAsync();
        var qt = await Service.CreateAsync(Request(m, Line(m.Item, qty: 10m), Line(m.Service, qty: 4m)), "kim", None);
        var (item, service) = (qt.Lines[0], qt.Lines[1]);
        var so = await Orders.CreateAsync(Order(m, Take(item, 7m), Take(service, 4m)), "kim", None);

        // Less of the first line and the second line removed
        so = await Orders.UpdateAsync(so.Id, Saved(so, Keep(so.Lines[0], 5m)), "kim", None);
        var changed = await Service.GetAsync(qt.Id, None);
        await Orders.DeleteAsync(so.Id, so.UpdatedAt, None);
        var restored = await Service.GetAsync(qt.Id, None);

        changed.Lines.Select(l => l.ConvertedQty).Should().Equal(5m, 0m);
        restored.Lines.Select(l => l.ConvertedQty).Should().Equal(0m, 0m);
        (await Orders.GetOpenQuotationLinesAsync(new(m.Customer, "USD"), None)).Where(o => o.QuotationId == qt.Id)
            .Select(o => o.RemainingQty).Should().Equal(10m, 4m);
    }

    [DatabaseFact, Trait("Id", "SD-UT-656"), Trait("Rule", "SD-BR-656")]
    public async Task ConvertedLines_CannotBeDeletedOrReduced_AndLockTheCustomerAndTheQuotation()
    {
        var m = await MastersAsync();
        var other = await MastersAsync();
        var qt = await Service.CreateAsync(Request(m, Line(m.Item, qty: 10m), Line(m.Service, qty: 2m)), "kim", None);
        await Orders.CreateAsync(Order(m, Take(qt.Lines[0], 4m)), "kim", None);
        qt = await Service.GetAsync(qt.Id, None);
        var converted = qt.Lines[0];

        var removed = () => Service.UpdateAsync(qt.Id, Saved(qt, KeepLine(qt.Lines[1])), "kim", None);
        var reduced = () => Service.UpdateAsync(qt.Id, Saved(qt, KeepLine(converted, 3m), KeepLine(qt.Lines[1])), "kim", None);
        var customer = () => Service.UpdateAsync(
            qt.Id, Saved(qt, KeepLine(converted), KeepLine(qt.Lines[1])) with { CustomerId = other.Customer }, "kim", None);
        var delete = () => Service.DeleteAsync(qt.Id, qt.UpdatedAt, None);

        foreach (var act in new[] { removed, reduced, customer })
        {
            (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("SD-E-656");
        }
        (await delete.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("SD-E-656");
        // The unconverted line goes and the converted one keeps at least its converted quantity
        var saved = await Service.UpdateAsync(qt.Id, Saved(qt, KeepLine(converted, 4m)), "lee", None);
        (saved.Status, saved.Lines.Single().Qty, saved.Lines.Single().ConvertedQty, saved.UpdatedBy).Should().Be(("CV", 4m, 4m, "lee"));
        var edit = () => Service.UpdateAsync(saved.Id, Saved(saved, KeepLine(saved.Lines[0], 5m)), "lee", None);
        (await edit.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("SD-E-656");
    }

    [DatabaseFact, Trait("Id", "SD-UT-656"), Trait("Id", "SD-UC-053-T04")]
    public async Task OpenQuotation_WithoutConversion_ChangesCustomerAndLines_AndIsDeleted()
    {
        var m = await MastersAsync();
        var other = await MastersAsync();
        var qt = await Service.CreateAsync(Request(m, Line(m.Item)), "kim", None);

        var saved = await Service.UpdateAsync(qt.Id, Saved(qt, KeepLine(qt.Lines[0], 3m), Line(m.Service)) with { CustomerId = other.Customer }, "lee", None);
        await Service.DeleteAsync(saved.Id, saved.UpdatedAt, None);

        (saved.CustomerId, saved.Lines.Count, saved.Lines[0].Qty).Should().Be((other.Customer, 2, 3m));
        await ((Func<Task>)(() => Service.GetAsync(qt.Id, None))).Should().ThrowAsync<NotFoundException>();
    }

    [DatabaseFact, Trait("Id", "SD-UT-655"), Trait("Rule", "SD-BR-655")]
    public async Task Lost_KeepsTheReason_HidesTheLines_AndReopenBringsThemBack()
    {
        var m = await MastersAsync();
        var qt = await Service.CreateAsync(Request(m, Line(m.Item)), "kim", None);

        var lost = await Service.MarkLostAsync(qt.Id, new(" Price too high ", qt.UpdatedAt), "lee", None);
        var hidden = await Orders.GetOpenQuotationLinesAsync(new(m.Customer, "USD"), None);
        var again = () => Service.MarkLostAsync(qt.Id, new("Again", lost.UpdatedAt), "lee", None);
        var edit = () => Service.UpdateAsync(lost.Id, Saved(lost, KeepLine(lost.Lines[0])), "lee", None);
        var take = () => Orders.CreateAsync(Order(m, Take(lost.Lines[0], 1m)), "kim", None);
        (await again.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("SD-E-655");
        (await edit.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("SD-E-656");
        (await take.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("SD-E-657");

        var reopened = await Service.ReopenAsync(qt.Id, new(lost.UpdatedAt), "kim", None);
        var reopenOpen = () => Service.ReopenAsync(qt.Id, new(reopened.UpdatedAt), "kim", None);

        (lost.Status, lost.LostReason).Should().Be(("LO", "Price too high"));
        hidden.Should().NotContain(o => o.QuotationId == qt.Id);
        (await reopenOpen.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("SD-E-655");
        (reopened.Status, reopened.LostReason).Should().Be(("OP", (string?)null));
        (await Orders.GetOpenQuotationLinesAsync(new(m.Customer, "USD"), None)).Should().Contain(o => o.QuotationId == qt.Id);
    }

    [DatabaseFact, Trait("Id", "SD-UT-655"), Trait("Rule", "SD-BR-655")]
    public async Task ConvertedQuotation_CannotBeLost()
    {
        var m = await MastersAsync();
        var qt = await Service.CreateAsync(Request(m, Line(m.Item, qty: 2m)), "kim", None);
        await Orders.CreateAsync(Order(m, Take(qt.Lines[0], 2m)), "kim", None);
        qt = await Service.GetAsync(qt.Id, None);

        var lost = () => Service.MarkLostAsync(qt.Id, new("Late", qt.UpdatedAt), "kim", None);

        (await lost.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("SD-E-655");
    }

    [DatabaseFact, Trait("Id", "SD-UC-053-T04")]
    public async Task StaleUpdatedAt_Is409()
    {
        var m = await MastersAsync();
        var qt = await Service.CreateAsync(Request(m, Line(m.Item)), "kim", None);
        await Service.UpdateAsync(qt.Id, Saved(qt, KeepLine(qt.Lines[0], 2m)), "kim", None);

        var update = () => Service.UpdateAsync(qt.Id, Saved(qt, KeepLine(qt.Lines[0], 3m)), "kim", None);
        var delete = () => Service.DeleteAsync(qt.Id, qt.UpdatedAt, None);
        var lost = () => Service.MarkLostAsync(qt.Id, new("x", qt.UpdatedAt), "kim", None);

        await update.Should().ThrowAsync<ConcurrencyException>();
        await delete.Should().ThrowAsync<ConcurrencyException>();
        await lost.Should().ThrowAsync<ConcurrencyException>();
    }

    [DatabaseFact, Trait("Id", "BC-UT-549"), Trait("Rule", "BC-BR-549")]
    public async Task UsCompany_CannotSaveAVatIncludedQuotation()
    {
        var m = await MastersAsync();

        var create = () => Service.CreateAsync(Request(m, Line(m.Item)) with { TaxIncluded = true }, "kim", None);

        (await create.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("BC-E-549");
        (await Service.SearchAsync(new(null, m.Customer, null, null, null), None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "BC-UT-550"), Trait("Id", "BC-UT-552"), Trait("Rule", "BC-BR-550"), Trait("Rule", "BC-BR-552"), Trait("Rule", "BC-BR-544")]
    public async Task KrCompany_VatIncludedQuotation_AddsVatToDefaultPrices_AndItsOrderTakesTheFlag()
    {
        var m = await MastersAsync();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            SELECT 'MAIN', 'Quro', 'US', 'USD', 'en', 'UTC', 't', 't' WHERE NOT EXISTS (SELECT 1 FROM bc_company);
            UPDATE bc_company SET country_code = 'KR';
            UPDATE bc_customer SET tax_included = true WHERE id = @Customer;
            """, new { m.Customer });
        try
        {
            // Default price 95 + 10% VAT = 104.5; the typed price 110 already includes it
            var qt = await Service.CreateAsync(Request(m, Line(m.Item, price: null), Line(m.Item, qty: 1m, price: 110m)), "kim", None);
            await connection.ExecuteAsync("UPDATE bc_customer SET tax_included = false WHERE id = @Customer", new { m.Customer });
            var so = await Orders.CreateAsync(Order(m, Take(qt.Lines[0], 10m)), "kim", None);
            var excluded = await Service.UpdateAsync(qt.Id, Saved(await Service.GetAsync(qt.Id, None), [.. qt.Lines.Select(l => KeepLine(l))]) with { TaxIncluded = false }, "kim", None);

            qt.TaxIncluded.Should().BeTrue();
            qt.Lines.Select(l => l.Prc).Should().Equal(104.5m, 110m);
            // 940.50 and 99.00 after the 10% discount hold their VAT
            (qt.SupplyAmt, qt.TaxAmt, qt.TotAmt).Should().Be((945m, 94.5m, 1039.5m));
            // The order follows its quotation, not the customer, and does not add VAT to the quoted price again
            (so.TaxIncluded, so.Lines.Single().SoPrc, so.SupplyAmt, so.TaxAmt).Should().Be((true, 104.5m, 855m, 85.5m));
            // Changing the flag keeps the prices and recalculates (BC-BR-551)
            excluded.Lines.Select(l => l.Prc).Should().Equal(104.5m, 110m);
            (excluded.TaxIncluded, excluded.SupplyAmt, excluded.TaxAmt).Should().Be((false, 1039.5m, 103.95m));
        }
        finally
        {
            await connection.ExecuteAsync("UPDATE bc_company SET country_code = 'US'");
        }
    }

    private static SaveQuotationRequest Request(Masters m, params SaveQuotationLineRequest[] lines) =>
        new(m.Customer, QtDt, null, null, null, null, null, null, null, null, null, null, null, null, lines, null);

    // A PUT sends the whole header as the screen shows it
    private static SaveQuotationRequest Saved(QuotationDto q, params SaveQuotationLineRequest[] lines) =>
        new(q.CustomerId, q.QuotationDt, q.ValidTo, q.CurrencyCode, q.ExchangeRate, q.ShipName, q.ShipAddr1, q.ShipAddr2, q.ShipCity, q.ShipState,
            q.ShipZipCode, q.ShipCountry, q.ShipPhone, q.Remarks, lines, q.UpdatedAt);

    private static SaveQuotationLineRequest Line(long item, decimal qty = 10m, decimal? price = 100m, long? taxCode = null) =>
        new(null, item, null, qty, price, null, taxCode);

    private static SaveQuotationLineRequest KeepLine(QuotationLineDto l, decimal? qty = null) =>
        new(l.Id, l.ItemId, l.ItemName, qty ?? l.Qty, l.Prc, l.DcCd ?? "", l.TaxCodeId);

    // An order the screen fills from the customer, with lines taken from quotation lines
    private static SaveSalesOrderRequest Order(Masters m, params SaveSalesOrderLineRequest[] lines) =>
        new(m.Customer, QtDt, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            lines, null);

    private static SaveSalesOrderRequest Saved(SalesOrderDto so, params SaveSalesOrderLineRequest[] lines) =>
        new(so.CustomerId, so.SoDt, so.ExpShipDt, so.DueDt, so.CurrencyCode, so.ExchangeRate, so.BillingFlow, so.Rep, so.Terms, so.ShipVia,
            so.FreightCharge, so.ShipName, so.ShipAddr1, so.ShipAddr2, so.ShipCity, so.ShipState, so.ShipZipCode, so.ShipCountry, so.ShipPhone,
            so.ShipFax, so.Remarks, lines, so.UpdatedAt);

    // The screen sends what it shows; the server uses the quotation line's price, discount and tax code anyway
    private static SaveSalesOrderLineRequest Take(QuotationLineDto l, decimal qty, decimal? price = null, string? dcCd = null) =>
        new(null, l.ItemId, null, qty, price, dcCd, null, l.Id);

    private static SaveSalesOrderLineRequest Keep(SalesOrderLineDto l, decimal qty) =>
        new(l.Id, l.ItemId, l.ItemName, qty, l.SoPrc, l.DcCd ?? "", l.TaxCodeId);

    private sealed record Masters(string Key, long Customer, long Item, long Service, long Vat10, long NoTax, string Discount);

    // The DEMO_A sales rep code, and a customer with a 10% VAT default code, a price level with a price for the item, a discount
    // status that is a discount code (-10%) and a Texas ship-to; an inventory item (standard 100) and a service item (standard 5)
    private async Task<Masters> MastersAsync()
    {
        var key = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var ids = await connection.QuerySingleAsync<(long Vat10, long NoTax, long Customer, long Item, long Service)>(
            """
            INSERT INTO sd_discount_rate (discount_code, rate, created_by, updated_by) VALUES ('D' || @Key, -10, 't', 't');
            INSERT INTO sys_code_minor (major_id, minor_code, sort_order, created_by, updated_by)
            SELECT m.id, 'DEMO_A', 1, 't', 't' FROM sys_code_major m
            WHERE m.major_code = 'SALES_REP' AND NOT EXISTS (SELECT 1 FROM sys_code_minor n WHERE n.major_id = m.id AND n.minor_code = 'DEMO_A');
            WITH t AS (INSERT INTO bc_tax_code (tax_code, tax_kind, rate, created_by, updated_by)
                       VALUES ('V' || @Key, 'VAT_STANDARD', 10, 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_customer (c_name, rep, terms, price_level, dc_status, billing_flow, currency_code, tax_code_id,
                                                ship_name, ship_addr1, ship_city, ship_state, ship_zip_code, ship_country, freight_charge,
                                                created_by, updated_by)
                       SELECT 'Customer ' || @Key, 'DEMO_A', 'NET_30', 'L' || @Key, 'D' || @Key, 'SHIP_THEN_BILL', 'USD', id,
                              'Ship ' || @Key, '1 Main St', 'Dallas', 'TX', '75001', 'USA', 'N', 't', 't' FROM t RETURNING id),
                 i AS (INSERT INTO bc_item (item_cd, item_name, type, so_usd_prc, created_by, updated_by)
                       VALUES ('I' || @Key, 'Bolt', 'INVENTORY', 100, 't', 't') RETURNING id),
                 s AS (INSERT INTO bc_item (item_cd, item_name, type, so_usd_prc, created_by, updated_by)
                       VALUES ('S' || @Key, 'Freight', 'SERVICE', 5, 't', 't') RETURNING id),
                 p AS (INSERT INTO bc_sales_price (price_level, item_id, sales_prc, created_by, updated_by)
                       SELECT 'L' || @Key, id, 95, 't', 't' FROM i RETURNING id)
            SELECT (SELECT id FROM t), (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE'), (SELECT id FROM c), (SELECT id FROM i),
                   (SELECT id FROM s)
            """,
            new { Key = key });
        return new Masters(key, ids.Customer, ids.Item, ids.Service, ids.Vat10, ids.NoTax, "D" + key);
    }

    private async Task<List<T>> QueryAsync<T>(string sql, object parameters)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return [.. await connection.QueryAsync<T>(sql, parameters)];
    }

    [GeneratedRegex(@"^QT2611\d{6}$")]
    private static partial Regex QtNumber();

    private sealed class FixedClock : IBusinessClock
    {
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => QuotationServiceTests.Today;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }
}
