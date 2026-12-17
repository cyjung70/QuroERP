using System.Globalization;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Common.Confirm;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Application.Sd.CreditApplications;
using QuroErp.Application.Sd.CreditMemos;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.SalesInvoices;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Application.Sd.Shipments;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Contracts.Sd.CreditMemos;
using QuroErp.Contracts.Sd.SalesInvoices;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.CreditApplications;
using QuroErp.Domain.Sd.CreditMemos;
using QuroErp.Domain.Sd.SalesInvoices;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Sd.CreditMemos;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.CreditApplications;

/// <summary>
/// CreditApplicationService with the Dapper repository on real PostgreSQL (SD-UC-030, SD-UC-031). Each test makes its own USD customer;
/// invoices are inserted open (total = balance) and Credit Memos are made by the Credit Memo service. Without a company the base
/// currency is USD.
/// </summary>
[Collection(CreditMemoSchemaDefinition.Name)]
public partial class CreditApplicationServiceTests(AuthSchemaFixture db)
{
    private const string I = CreditApplicationRules.FromInvoice;
    private const string C = CreditApplicationRules.FromReceipt;
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 12, 5);

    private CreditApplicationService Service => new(
        db.Get<ICreditApplicationRepository>(), db.Get<ILocalizationRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company, db.Publisher());

    private CreditMemoService CreditMemos => new(
        db.Get<ICreditMemoRepository>(), db.Get<ICustomerRepository>(), db.Get<ISalesOrderRepository>(), db.Get<IShipmentRepository>(),
        db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company), db.Get<ILocalizationRepository>(),
        db.Get<IBusinessPlaceRepository>(), Rates, new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        new CodeValidator(db.Get<ICodeRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company), db.Get<IUnitOfWorkFactory>(), db.Company, db.Publisher(), db.SalesDocuments());

    private SalesInvoiceService Invoices => new(
        db.Get<ISalesInvoiceRepository>(), db.Get<IShipmentRepository>(), db.Get<ISalesOrderRepository>(), db.Get<ICustomerRepository>(),
        db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company), db.Get<ILocalizationRepository>(),
        db.Get<IBusinessPlaceRepository>(), db.Get<IWarehouseRepository>(), Rates,
        new InventoryService(
            db.Get<IInventoryRepository>(), db.Get<IInventorySettingRepository>(), db.Get<ISetComponentRepository>(),
            new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), db.Get<ICompanyReferenceRepository>(), db.Company),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        new CodeValidator(db.Get<ICodeRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company), new FixedClock(), db.Get<IUnitOfWorkFactory>(),
        db.Company, db.Publisher(), db.SalesDocuments(), db.Get<IDocumentConfirmRepository>());

    private ExchangeRateService Rates => new(
        db.Get<IExchangeRateRepository>(), db.Get<ICurrencyRepository>(), db.Get<ILocalizationRepository>(), new FixedClock(),
        db.Get<IUnitOfWorkFactory>(), db.Company);

    [DatabaseFact, Trait("Id", "SD-UC-030-T01"), Trait("Id", "SD-UT-253"), Trait("Id", "SD-UT-258"), Trait("Id", "SD-UT-259")]
    public async Task OneCreditMemo_SplitOverTwoInvoices_MovesAllThreeBalances()
    {
        var m = await MastersAsync();
        var first = await InvoiceAsync(m, 100m);
        var second = await InvoiceAsync(m, 80m);
        var cm = await CreditMemoAsync(m, 150m);

        var window = await Service.GetAsync(first, I, None);
        var one = await Service.SaveAsync(first, I, Save(window, Line(cm.Id, 100m)), "kim", None);
        var two = await Service.SaveAsync(second, I, Save(await Service.GetAsync(second, I, None), Line(cm.Id, 30m)), "kim", None);

        window.CreditMemos.Should().ContainSingle().Which.Should().Be(new AvailableCreditMemoDto(cm.Id, cm.DnNo, cm.DnDt, 150m, 150m));
        (one.BalAmt, one.Status, one.AppliedAmt, one.TotalAmt, one.ClsDt).Should().Be((0m, "CL", 100m, 100m, (DateOnly?)Day));
        one.Lines.Should().ContainSingle().Which.Should().Match<CreditApplicationLineDto>(
            l => l.CmNo == cm.DnNo && l.TotDnAmt == 150m && l.CreditAmt == 150m && l.ClsAmt == 100m && l.RemainingAmt == 50m);
        (two.BalAmt, two.Status).Should().Be((50m, "PA"));
        two.Lines.Single().CreditAmt.Should().Be(50m, "the credit left when it was applied (SD-BR-258)");
        two.CreditMemos.Single().CreditAmt.Should().Be(20m);
        (await StoredAsync(cm.Id)).Should().Be(("PA", -150m, -20m));
        (await CreditMemos.GetAsync(cm.Id, None)).Applied.Should().BeTrue();
    }

    [DatabaseFact, Trait("Id", "SD-UC-030-T02"), Trait("Id", "SD-UT-251"), Trait("Id", "SD-UT-262")]
    public async Task AnotherCustomersCreditMemo_AVoidInvoice_AndAnotherCurrency_AreRefused()
    {
        var m = await MastersAsync();
        var other = await MastersAsync();
        var invoice = await InvoiceAsync(m, 100m);
        var voided = await InvoiceAsync(m, 100m, status: "VO");
        var otherCm = await CreditMemoAsync(other, 50m);
        var cm = await CreditMemoAsync(m, 50m);
        var window = await Service.GetAsync(invoice, I, None);
        var voidWindow = await Service.GetAsync(voided, I, None);

        var customer = () => Service.SaveAsync(invoice, I, Save(window, Line(otherCm.Id, 10m)), "kim", None);
        var voidInvoice = () => Service.SaveAsync(voided, I, Save(voidWindow, Line(cm.Id, 10m)), "kim", None);
        await ExecuteAsync("UPDATE sd_sales_invoice SET currency_code = 'EUR', exchange_rate = 1.1 WHERE id = @Id", cm.Id);
        var currency = () => Service.SaveAsync(invoice, I, Save(window, Line(cm.Id, 10m)), "kim", None);

        (await customer.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == CreditApplicationRules.DocumentCode && (string)e.Args[0] == otherCm.DnNo);
        (await voidInvoice.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditApplicationRules.DocumentCode);
        (await currency.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditApplicationRules.CurrencyCode);
        (await Service.GetAsync(invoice, I, None)).Should().Match<CreditApplicationDto>(
            d => d.BalAmt == 100m && d.Lines.Count == 0 && d.CreditMemos.Count == 0, "the EUR Credit Memo is not offered to a USD invoice");
    }

    [DatabaseFact, Trait("Id", "SD-UC-030-T03"), Trait("Id", "SD-UT-252")]
    public async Task ZeroNegativeAndTooLargeAmounts_AreRefused_AndNothingIsSaved()
    {
        var m = await MastersAsync();
        var invoice = await InvoiceAsync(m, 40m);
        var cm = await CreditMemoAsync(m, 50m);
        var window = await Service.GetAsync(invoice, I, None);

        foreach (var amount in new[] { 0m, -1m, 50.01m, 40.01m })
        {
            var act = () => Service.SaveAsync(invoice, I, Save(window, Line(cm.Id, amount)), "kim", None);
            (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditApplicationRules.AmountCode);
        }
        (await Service.GetAsync(invoice, I, None)).Should().BeEquivalentTo(window);
        (await StoredAsync(cm.Id)).Should().Be(("OP", -50m, -50m));
    }

    [DatabaseFact, Trait("Id", "SD-UC-030-T04"), Trait("Id", "SD-UT-253"), Trait("Id", "SD-UT-256")]
    public async Task DeletingALine_GivesBothBalancesBack_AndTheLastOneTakesTheHeader()
    {
        var m = await MastersAsync();
        var invoice = await InvoiceAsync(m, 100m);
        var a = await CreditMemoAsync(m, 30m);
        var b = await CreditMemoAsync(m, 20m);
        var both = await Service.SaveAsync(invoice, I, Save(await Service.GetAsync(invoice, I, None), Line(a.Id, 30m), Line(b.Id, 20m)), "kim", None);

        var oneLeft = await Service.SaveAsync(invoice, I, Save(both, Keep(both.Lines[1])), "kim", None);
        var none = await Service.SaveAsync(invoice, I, Save(oneLeft), "kim", None);

        (both.BalAmt, both.TotalAmt).Should().Be((50m, 50m));
        (oneLeft.BalAmt, oneLeft.TotalAmt, oneLeft.Lines.Single().CreditMemoId).Should().Be((80m, 20m, b.Id));
        (await StoredAsync(a.Id)).Should().Be(("OP", -30m, -30m));
        (none.BalAmt, none.Status, none.TotalAmt, none.ClsDt, none.Lines.Count).Should().Be((100m, "OP", 0m, (DateOnly?)null, 0));
        (await CountAsync("SELECT count(*) FROM sd_cm_apply WHERE sales_invoice_id = @Id", invoice)).Should().Be(0);
        (await StoredAsync(b.Id)).Should().Be(("OP", -20m, -20m));
    }

    [DatabaseFact, Trait("Id", "SD-UC-030-T05"), Trait("Id", "SD-UT-261")]
    public async Task WhileApplied_NeitherDocumentChanges_AndOnceTheLinesAreGone_BothDoAgain()
    {
        var m = await MastersAsync();
        var invoice = await InvoiceAsync(m, 100m);
        var cm = await CreditMemoAsync(m, 30m);
        var applied = await Service.SaveAsync(invoice, I, Save(await Service.GetAsync(invoice, I, None), Line(cm.Id, 30m)), "kim", None);

        var appliedCm = await CreditMemos.GetAsync(cm.Id, None);
        var cmUpdate = () => CreditMemos.UpdateAsync(cm.Id, CmRequest(m, 30m) with { UpdatedAt = appliedCm.UpdatedAt }, "kim", None);
        var cmDelete = () => CreditMemos.DeleteAsync(cm.Id, appliedCm.UpdatedAt, "kim", None);
        var invoiceUpdate = () => Invoices.UpdateAsync(invoice, InvoiceRequest(m, applied.UpdatedAt), "kim", None);
        var invoiceVoid = () => Invoices.VoidAsync(invoice, applied.UpdatedAt, "kim", None);
        var invoiceDelete = () => Invoices.DeleteAsync(invoice, applied.UpdatedAt, "kim", None);

        (await cmUpdate.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.LockedCode);
        (await cmDelete.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.LockedCode);
        (await invoiceUpdate.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesInvoiceRules.PaidCode);
        (await invoiceVoid.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesInvoiceRules.PaidCode);
        (await invoiceDelete.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesInvoiceRules.PaidCode);

        var cleared = await Service.SaveAsync(invoice, I, Save(applied), "kim", None);
        await CreditMemos.DeleteAsync(cm.Id, (await CreditMemos.GetAsync(cm.Id, None)).UpdatedAt, "kim", None);
        (await Invoices.VoidAsync(invoice, cleared.UpdatedAt, "kim", None)).Status.Should().Be("VO");
    }

    [DatabaseFact, Trait("Id", "SD-UC-030-T06"), Trait("Id", "SD-UT-257")]
    public async Task EachLine_KeepsItsDate_AndTheHeaderShowsTheLastApplication()
    {
        var m = await MastersAsync();
        var invoice = await InvoiceAsync(m, 100m);
        var a = await CreditMemoAsync(m, 10m);
        var b = await CreditMemoAsync(m, 10m);
        var first = await Service.SaveAsync(invoice, I, Save(await Service.GetAsync(invoice, I, None), Line(a.Id, 10m)) with { ClsDt = Day.AddDays(-3) }, "kim", None);

        var second = await Service.SaveAsync(invoice, I, Save(first, Keep(first.Lines[0]), Line(b.Id, 10m)), "kim", None);
        var firstGone = await Service.SaveAsync(invoice, I, Save(second, Keep(second.Lines[1])) with { ClsDt = Day.AddDays(9) }, "kim", None);

        second.Lines.Select(l => l.ClsDt).Should().Equal(Day.AddDays(-3), Day);
        second.ClsDt.Should().Be(Day);
        firstGone.ClsDt.Should().Be(Day, "no line was added, so the request date is not used");
        (await QueryAsync<DateOnly>("SELECT cls_dt FROM sd_cm_apply WHERE sales_invoice_id = @Id", new { Id = invoice })).Should().Equal(Day);
    }

    [DatabaseFact, Trait("Id", "SD-UC-030-T07"), Trait("Id", "SD-UT-253")]
    public async Task TwoApplicationsAtOnce_NeverUseMoreThanTheCreditMemosCredit()
    {
        var m = await MastersAsync();
        var first = await InvoiceAsync(m, 100m);
        var second = await InvoiceAsync(m, 100m);
        var cm = await CreditMemoAsync(m, 100m);
        var windows = new[] { await Service.GetAsync(first, I, None), await Service.GetAsync(second, I, None) };

        var results = await Task.WhenAll(windows.Select(async w =>
        {
            try
            {
                await Service.SaveAsync(w.SalesInvoiceId, I, Save(w, Line(cm.Id, 60m)), "kim", None);
                return "saved";
            }
            catch (DomainException e)
            {
                return e.Code;
            }
        }));

        results.Should().BeEquivalentTo("saved", CreditApplicationRules.AmountCode);
        (await StoredAsync(cm.Id)).Should().Be(("PA", -100m, -40m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-255"), Trait("Id", "SD-UT-254")]
    public async Task AStaleOrMissingUpdatedAt_Is409_AndAChangedOrRepeatedSavedLineIsRefused()
    {
        var m = await MastersAsync();
        var invoice = await InvoiceAsync(m, 100m);
        var cm = await CreditMemoAsync(m, 50m);
        var window = await Service.GetAsync(invoice, I, None);
        var saved = await Service.SaveAsync(invoice, I, Save(window, Line(cm.Id, 10m)), "kim", None);

        var stale = () => Service.SaveAsync(invoice, I, Save(window), "kim", None);
        var missing = () => Service.SaveAsync(invoice, I, Save(saved) with { UpdatedAt = null }, "kim", None);
        var changed = () => Service.SaveAsync(invoice, I, Save(saved, Keep(saved.Lines[0]) with { ClsAmt = 11m }), "kim", None);
        var again = () => Service.SaveAsync(invoice, I, Save(saved, Keep(saved.Lines[0]), Line(cm.Id, 5m)), "kim", None);
        var noLines = () => Service.SaveAsync(invoice, I, Save(saved) with { Lines = null! }, "kim", None);

        await stale.Should().ThrowAsync<ConcurrencyException>();
        await missing.Should().ThrowAsync<ConcurrencyException>();
        (await changed.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditApplicationRules.SavedLineCode);
        (await again.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditApplicationRules.DuplicateCode);
        (await noLines.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditApplicationRules.RequiredCode);
        (await Service.GetAsync(invoice, I, None)).Should().BeEquivalentTo(saved);
    }

    [DatabaseFact, Trait("Id", "SD-UT-259"), Trait("Id", "SD-UT-254")]
    public async Task EachPathHasItsOwnApplication_AndTheWindowCountsEveryPathAndTheReceipts()
    {
        var m = await MastersAsync();
        var invoice = await InvoiceAsync(m, 100m);
        var a = await CreditMemoAsync(m, 30m);
        var b = await CreditMemoAsync(m, 20m);
        await ExecuteAsync(
            """
            WITH r AS (INSERT INTO sd_ar_receipt (cls_ar_no, customer_id, pay_method, cls_dt, receive_amt, currency_code, exchange_rate,
                                                  business_place_id, created_by, updated_by)
                       SELECT 'CR-APPLY-' || @Id, customer_id, 'CHECK', dn_dt, 10, 'USD', 1, business_place_id, 't', 't'
                       FROM sd_sales_invoice WHERE id = @Id
                       RETURNING id)
            INSERT INTO sd_ar_clear (ar_receipt_id, seq, sales_invoice_id, cls_dt, cls_amt, dc_amt, created_by, updated_by)
            SELECT r.id, 1, @Id, '2026-12-01', 8, 2, 't', 't' FROM r;
            UPDATE sd_sales_invoice SET bal_amt = 90, status = 'PA' WHERE id = @Id;
            """,
            invoice);

        await Service.SaveAsync(invoice, I, Save(await Service.GetAsync(invoice, I, None), Line(a.Id, 30m)), "kim", None);
        var fromReceipt = await Service.SaveAsync(
            invoice, CreditApplicationRules.FromReceipt, Save(await Service.GetAsync(invoice, "C", None), Line(b.Id, 20m)), "kim", None);
        var unknown = () => Service.GetAsync(invoice, "X", None);
        var creditMemoAsInvoice = () => Service.GetAsync(a.Id, I, None);

        (fromReceipt.ApplyFlag, fromReceipt.PaidAmt, fromReceipt.AppliedAmt, fromReceipt.TotalAmt, fromReceipt.BalAmt)
            .Should().Be(("C", 10m, 50m, 20m, 40m));
        fromReceipt.Lines.Should().ContainSingle().Which.CreditMemoId.Should().Be(b.Id);
        (await Service.GetAsync(invoice, I, None)).Lines.Should().ContainSingle().Which.CreditMemoId.Should().Be(a.Id);
        (await unknown.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditApplicationRules.RequiredCode);
        await creditMemoAsInvoice.Should().ThrowAsync<NotFoundException>();
    }

    [DatabaseFact, Trait("Id", "SD-UC-031-T01"), Trait("Id", "SD-UT-260"), Trait("Id", "SD-UT-118")]
    public async Task ApplyingFromTheReceipt_GivesBackTheBalanceTheCreditColumnAndTheAvailableCredit()
    {
        var m = await MastersAsync();
        var invoice = await InvoiceAsync(m, 100m);
        var cm = await CreditMemoAsync(m, 30m);
        await CreditMemoAsync(m, 15m);

        var window = await Service.GetAsync(invoice, C, None);
        var saved = await Service.SaveAsync(invoice, C, Save(window, Line(cm.Id, 20m)), "kim", None);
        var stored = await Invoices.GetAsync(invoice, None);

        (window.ApplyFlag, window.AvailableCredit, window.CreditMemos.Count).Should().Be(("C", 45m, 2));
        (saved.BalAmt, saved.Status, saved.AppliedAmt, saved.TotalAmt, saved.AvailableCredit).Should().Be((80m, "PA", 20m, 20m, 25m));
        (stored.BalAmt, stored.CreditApplied, stored.AvailableCredit).Should().Be((80m, 20m, 25m));
        (await StoredAsync(cm.Id)).Should().Be(("PA", -30m, -10m));
    }

    [DatabaseFact, Trait("Id", "SD-UC-031-T02"), Trait("Id", "SD-UT-260")]
    public async Task TheHistory_ShowsBothPathsOfTheGivenInvoices_ByInvoiceAndDate()
    {
        var m = await MastersAsync();
        var first = await InvoiceAsync(m, 100m);
        var second = await InvoiceAsync(m, 100m);
        var notAsked = await InvoiceAsync(m, 100m);
        var a = await CreditMemoAsync(m, 30m);
        var b = await CreditMemoAsync(m, 40m);
        await Service.SaveAsync(first, I, Save(await Service.GetAsync(first, I, None), Line(a.Id, 10m)) with { ClsDt = Day.AddDays(-2) }, "kim", None);
        await Service.SaveAsync(first, C, Save(await Service.GetAsync(first, C, None), Line(b.Id, 15m)), "kim", None);
        await Service.SaveAsync(second, C, Save(await Service.GetAsync(second, C, None), Line(a.Id, 5m)), "kim", None);
        await Service.SaveAsync(notAsked, I, Save(await Service.GetAsync(notAsked, I, None), Line(b.Id, 1m)), "kim", None);
        var numbers = (await QueryAsync<(long, string)>(
            "SELECT id, dn_no FROM sd_sales_invoice WHERE id = ANY(@Ids)", new { Ids = new[] { first, second } })).ToDictionary(r => r.Item1, r => r.Item2);

        var history = await Service.HistoryAsync($" {second}, {first},{first},999999999 ", None);

        var expected = new[]
        {
            (first, I, Day.AddDays(-2), a.DnNo, 30m, 10m, 20m),
            (first, C, Day, b.DnNo, 40m, 15m, 25m),
            (second, C, Day, a.DnNo, 20m, 5m, 15m),
        }.OrderBy(r => numbers[r.Item1], StringComparer.Ordinal).ThenBy(r => r.Item3).ToList();
        history.Select(h => (h.SalesInvoiceId, h.ApplyFlag, h.ClsDt, h.CmNo, h.CreditAmt, h.ClsAmt, h.RemainingAmt)).Should().Equal(expected);
        history.Select(h => h.DnNo).Should().Equal(expected.Select(r => numbers[r.Item1]));
    }

    [DatabaseFact, Trait("Id", "SD-UC-031-T03"), Trait("Id", "SD-UT-254"), Trait("Id", "SD-UT-256")]
    public async Task TheInvoiceAndReceiptPaths_KeepTheirOwnHeader_AndClearingOneLeavesTheOther()
    {
        var m = await MastersAsync();
        var invoice = await InvoiceAsync(m, 100m);
        var cm = await CreditMemoAsync(m, 50m);
        await Service.SaveAsync(invoice, I, Save(await Service.GetAsync(invoice, I, None), Line(cm.Id, 10m)), "kim", None);
        var fromReceipt = await Service.SaveAsync(invoice, C, Save(await Service.GetAsync(invoice, C, None), Line(cm.Id, 20m)), "kim", None);

        var flags = await QueryAsync<string>("SELECT apply_flag FROM sd_cm_apply WHERE sales_invoice_id = @Id ORDER BY apply_flag", new { Id = invoice });
        var cleared = await Service.SaveAsync(invoice, C, Save(fromReceipt), "kim", None);

        flags.Should().Equal("C", "I");
        (fromReceipt.AppliedAmt, fromReceipt.TotalAmt).Should().Be((30m, 20m), "the Credit column counts both paths, TotalAmt this one");
        (cleared.BalAmt, cleared.AppliedAmt, cleared.TotalAmt, cleared.AvailableCredit).Should().Be((90m, 10m, 0m, 40m));
        (await QueryAsync<string>("SELECT apply_flag FROM sd_cm_apply WHERE sales_invoice_id = @Id", new { Id = invoice })).Should().Equal("I");
        (await Service.GetAsync(invoice, I, None)).Lines.Should().ContainSingle().Which.ClsAmt.Should().Be(10m);
    }

    [DatabaseFact, Trait("Id", "SD-UC-031-T04"), Trait("Id", "SD-UT-252")]
    public async Task FromTheReceipt_AnAmountAboveTheCreditOrTheBalance_IsRefused()
    {
        var m = await MastersAsync();
        var invoice = await InvoiceAsync(m, 40m);
        var cm = await CreditMemoAsync(m, 50m);
        var window = await Service.GetAsync(invoice, C, None);

        foreach (var amount in new[] { 50.01m, 40.01m })
        {
            var act = () => Service.SaveAsync(invoice, C, Save(window, Line(cm.Id, amount)), "kim", None);
            (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditApplicationRules.AmountCode);
        }
        (await Service.GetAsync(invoice, C, None)).Should().BeEquivalentTo(window);
    }

    [DatabaseFact, Trait("Id", "SD-UT-260")]
    public async Task TheHistory_OfAnotherCompany_IsEmpty_AndBadIdsAreRefused()
    {
        var m = await MastersAsync();
        var invoice = await InvoiceAsync(m, 100m);
        var cm = await CreditMemoAsync(m, 50m);
        await Service.SaveAsync(invoice, C, Save(await Service.GetAsync(invoice, C, None), Line(cm.Id, 10m)), "kim", None);
        var other = new CreditApplicationService(
            db.Get<ICreditApplicationRepository>(), db.Get<ILocalizationRepository>(), db.Get<IUnitOfWorkFactory>(),
            new FixedCompany(await OtherCompanyAsync()), db.Publisher());

        (await Service.HistoryAsync(invoice.ToString(CultureInfo.InvariantCulture), None)).Should().ContainSingle();
        (await other.HistoryAsync(invoice.ToString(CultureInfo.InvariantCulture), None)).Should().BeEmpty();
        (await ((Func<Task>)(() => Service.HistoryAsync("1,x", None))).Should().ThrowAsync<DomainException>())
            .Which.Code.Should().Be(CreditApplicationRules.RequiredCode);
    }

    private static SaveCreditApplicationRequest Save(CreditApplicationDto d, params SaveCreditApplicationLineRequest[] lines) =>
        new(Day, lines, d.UpdatedAt);

    private static SaveCreditApplicationLineRequest Line(long creditMemoId, decimal amount) => new(null, creditMemoId, amount);

    private static SaveCreditApplicationLineRequest Keep(CreditApplicationLineDto l) => new(l.Id, l.CreditMemoId, l.ClsAmt);

    private static SaveCreditMemoRequest CmRequest(Masters m, decimal amount) =>
        new(m.Customer, Day, "DEMO_A", null, null, [new(null, m.Service, null, 1m, amount, m.NoTax)], null);

    private static SaveSalesInvoiceRequest InvoiceRequest(Masters m, DateTimeOffset updatedAt) =>
        new(m.Customer, Day, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, [],
            updatedAt);

    private async Task<CreditMemoDto> CreditMemoAsync(Masters m, decimal amount) =>
        await CreditMemos.CreateAsync(CmRequest(m, amount), "kim", None);

    private sealed record Masters(long Customer, long Service, long NoTax);

    // A USD customer with rep DEMO_A and a service item; amounts without tax
    private async Task<Masters> MastersAsync()
    {
        var key = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(
            """
            INSERT INTO sys_code_minor (major_id, minor_code, sort_order, created_by, updated_by)
            SELECT m.id, 'DEMO_A', 1, 't', 't' FROM sys_code_major m
            WHERE m.major_code = 'SALES_REP' AND NOT EXISTS (SELECT 1 FROM sys_code_minor n WHERE n.major_id = m.id AND n.minor_code = 'DEMO_A');
            """);
        var ids = await connection.QuerySingleAsync<(long Customer, long Service, long NoTax)>(
            """
            WITH c AS (INSERT INTO bc_customer (c_name, terms, billing_flow, currency_code, rep, city, zip_code, created_by, updated_by)
                       VALUES ('Customer ' || @Key, 'NET_30', 'BILL_THEN_SHIP', 'USD', 'DEMO_A', 'Dallas', '75001', 't', 't') RETURNING id),
                 s AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('S' || @Key, 'Rebate', 'SERVICE', 't', 't') RETURNING id)
            SELECT (SELECT id FROM c), (SELECT id FROM s), (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE')
            """,
            new { Key = key });
        return new Masters(ids.Customer, ids.Service, ids.NoTax);
    }

    // An open BILL_THEN_SHIP invoice without lines, total = balance (a void one has both 0)
    private async Task<long> InvoiceAsync(Masters m, decimal total, string status = "OP")
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var amount = status == "VO" ? 0m : total;
        return await connection.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, type, status, customer_id, dn_dt, warehouse_id, currency_code, exchange_rate, business_place_id,
                                          billing_flow, rep, supply_amt, tax_amt, tot_dn_amt, bal_amt, tot_base_amt, created_by, updated_by)
            SELECT 'IV-APPLY-' || substr(md5(random()::text), 1, 10), 'IV', @Status, @Customer, @Day,
                   (SELECT id FROM bc_warehouse WHERE is_default), 'USD', 1, (SELECT id FROM bc_business_place WHERE is_default),
                   'BILL_THEN_SHIP', 'DEMO_A', @Amount, 0, @Amount, @Amount, @Amount, 't', 't'
            RETURNING id
            """,
            new { Status = status, m.Customer, Day, Amount = amount });
    }

    private async Task<(string Status, decimal TotDnAmt, decimal BalAmt)> StoredAsync(long id) =>
        (await QueryAsync<(string, decimal, decimal)>("SELECT status, tot_dn_amt, bal_amt FROM sd_sales_invoice WHERE id = @Id", new { Id = id }))
        .Single();

    private async Task<int> CountAsync(string sql, long id) => (await QueryAsync<int>(sql, new { Id = id })).Single();

    private async Task ExecuteAsync(string sql, long id)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(sql, new { Id = id });
    }

    private async Task<List<T>> QueryAsync<T>(string sql, object parameters)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return [.. await connection.QueryAsync<T>(sql, parameters)];
    }

    // A second company, committed like the service's own writes
    private async Task<long> OtherCompanyAsync()
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES (@Code, 'Other company', 'US', 'USD', 'en', 'America/New_York', 'DOCUMENT', 't', 't') RETURNING id
            """,
            new { Code = "OC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant() });
    }

    private sealed class FixedCompany(long companyId) : ICompanyContext
    {
        public long CompanyId { get; } = companyId;
    }

    private sealed class FixedClock : IBusinessClock
    {
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => Day;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }
}
