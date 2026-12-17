using System.Globalization;
using System.Text.RegularExpressions;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Common.Confirm;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Application.Sd.CreditMemos;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.SalesInvoices;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Application.Sd.Shipments;
using QuroErp.Contracts.Sd.CreditMemos;
using QuroErp.Contracts.Sd.SalesInvoices;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.CreditMemos;
using QuroErp.Domain.Sd.SalesInvoices;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.CreditMemos;

/// <summary>Own schema for Credit Memo tests: the services commit, so their rows must not reach other test classes.</summary>
[CollectionDefinition(Name)]
public sealed class CreditMemoSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "CreditMemoSchema";
}

/// <summary>
/// CreditMemoService with the Dapper repositories on real PostgreSQL (SD-UC-004). Without a company the base currency is USD. Each
/// test makes its own customer (USD, 10% VAT default tax code, rep DEMO_A), an inventory item, a service and a Kit.
/// </summary>
[Collection(CreditMemoSchemaDefinition.Name)]
public partial class CreditMemoServiceTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly CmDt = new(2026, 11, 12);

    private CreditMemoService Service => new(
        db.Get<ICreditMemoRepository>(), db.Get<ICustomerRepository>(), db.Get<ISalesOrderRepository>(), db.Get<IShipmentRepository>(),
        db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company), db.Get<ILocalizationRepository>(),
        db.Get<IBusinessPlaceRepository>(), Rates, new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        new CodeValidator(db.Get<ICodeRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company), db.Get<IUnitOfWorkFactory>(), db.Company, db.Publisher(), db.SalesDocuments());

    private SalesInvoiceService Invoices => new(
        db.Get<ISalesInvoiceRepository>(), db.Get<IShipmentRepository>(), db.Get<ISalesOrderRepository>(), db.Get<ICustomerRepository>(),
        db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company), db.Get<ILocalizationRepository>(),
        db.Get<IBusinessPlaceRepository>(), db.Get<IWarehouseRepository>(), Rates, Inventory,
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        new CodeValidator(db.Get<ICodeRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company), new FixedClock(), db.Get<IUnitOfWorkFactory>(),
        db.Company, db.Publisher(), db.SalesDocuments(), db.Get<IDocumentConfirmRepository>());

    private CreditMemoPrintService Print => new(
        Service, db.Get<ICreditMemoRepository>(), db.Get<ICustomerRepository>(), db.Get<ICompanyRepository>(), db.Get<IBusinessPlaceRepository>(),
        db.Get<ILocalizationRepository>(), new FakeDocument(), new FakeDocument(), db.Get<IUnitOfWorkFactory>(), db.Company);

    private ExchangeRateService Rates => new(
        db.Get<IExchangeRateRepository>(), db.Get<ICurrencyRepository>(), db.Get<ILocalizationRepository>(), new FixedClock(),
        db.Get<IUnitOfWorkFactory>(), db.Company);

    private InventoryService Inventory => new(
        db.Get<IInventoryRepository>(), db.Get<IInventorySettingRepository>(), db.Get<ISetComponentRepository>(),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), db.Get<ICompanyReferenceRepository>(), db.Company);

    [DatabaseFact, Trait("Id", "SD-UC-004-T01"), Trait("Id", "SD-UT-201"), Trait("Id", "SD-UT-204"), Trait("Id", "SD-UT-205"),
     Trait("Id", "SD-UT-206"), Trait("Id", "SD-UT-208"), Trait("Id", "SD-UT-209"), Trait("Id", "SD-UT-231")]
    public async Task Create_SavesHeaderAndLinesNegative_WithANewNumber_AndReadsThemPositive()
    {
        var m = await MastersAsync();

        var cm = await Service.CreateAsync(
            Request(m, Line(m.Item, 2m, 100m), Line(m.Service, 1m, 30m, m.NoTax)) with { Reasons = [false, true], Remarks = " Price fix " },
            "kim", None);

        CreditMemoNumber().IsMatch(cm.DnNo).Should().BeTrue(cm.DnNo);
        (cm.Status, cm.CustomerId, cm.DnDt, cm.CurrencyCode, cm.ExchangeRate, cm.Rep, cm.Remarks, cm.Applied, cm.MadeByDocument)
            .Should().Be(("OP", m.Customer, CmDt, "USD", 1m, "DEMO_A", "Price fix", false, false));
        (cm.City, cm.ZipCode).Should().Be(("Dallas", "75001"));
        cm.Reasons.Should().Equal(false, true, false, false, false, false, false, false);
        cm.Lines.Select(l => (l.Seq, l.ItemId, l.DnQty, l.DnPrc, l.DnAmt, l.TaxCodeId, l.SupplyAmt, l.TaxAmt)).Should().Equal(
            (1, m.Item, 2m, 100m, 200m, m.Vat10, 200m, 20m), (2, m.Service, 1m, 30m, 30m, m.NoTax, 30m, 0m));
        (cm.SupplyAmt, cm.TaxAmt, cm.TotDnAmt, cm.BalAmt, cm.TotBaseAmt).Should().Be((230m, 20m, 250m, 250m, 250m));

        (await StoredAsync(cm.Id)).Should().Be(("CM", "OP", -230m, -20m, -250m, -250m));
        (await StoredLinesAsync(cm.Id)).Should().Equal((-2m, 100m, -200m, -200m, -20m, false), (-1m, 30m, -30m, -30m, 0m, false));
        (await CountAsync("SELECT count(*) FROM mm_goods_movement WHERE ref_key = (SELECT dn_no FROM sd_sales_invoice WHERE id = @Id)", cm.Id))
            .Should().Be(0, "a Credit Memo moves no stock");
        (await Service.GetAsync(cm.Id, None)).Should().BeEquivalentTo(cm);
        (await Service.SearchAsync(new(cm.DnNo, m.Customer, CmDt, CmDt), None))
            .Should().ContainSingle(s => s.Id == cm.Id && s.TotDnAmt == 250m && s.BalAmt == 250m && s.Status == "OP");
    }

    [DatabaseFact, Trait("Id", "SD-UC-004-T02"), Trait("Id", "SD-UT-211"), Trait("Id", "SD-UT-209")]
    public async Task Update_ChangesSavedLines_AddsAndDeletesLines_AndComputesTheTotalsAgain()
    {
        var m = await MastersAsync();
        var cm = await Service.CreateAsync(Request(m, Line(m.Item, 2m, 100m), Line(m.Service, 1m, 30m, m.NoTax)), "kim", None);

        // The first line's qty, price and tax code change; the second is left out; a new one is added
        var saved = await Service.UpdateAsync(
            cm.Id,
            Saved(cm, Keep(cm.Lines[0]) with { DnQty = 3m, DnPrc = 50m, TaxCodeId = m.NoTax }, Line(m.Service, 2m, 10m, m.Vat10)),
            "kim", None);

        saved.Lines.Select(l => (l.Id, l.Seq, l.DnQty, l.DnPrc, l.DnAmt, l.TaxCodeId)).Should().Equal(
            (cm.Lines[0].Id, 1, 3m, 50m, 150m, m.NoTax), (saved.Lines[1].Id, 3, 2m, 10m, 20m, m.Vat10));
        (saved.SupplyAmt, saved.TaxAmt, saved.TotDnAmt, saved.BalAmt).Should().Be((170m, 2m, 172m, 172m));
        (await StoredAsync(cm.Id)).Should().Be(("CM", "OP", -170m, -2m, -172m, -172m));

        await Service.DeleteAsync(cm.Id, saved.UpdatedAt, "kim", None);
        var get = () => Service.GetAsync(cm.Id, None);
        await get.Should().ThrowAsync<NotFoundException>();
        (await CountAsync("SELECT count(*) FROM sd_sales_invoice_line WHERE sales_invoice_id = @Id", cm.Id)).Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "SD-UC-004-T03")]
    public async Task AFailedSave_RollsEverythingBack()
    {
        var m = await MastersAsync();

        // The first line is fine; the second line's price is 0, found after the customer and currency were read
        var act = () => Service.CreateAsync(Request(m, Line(m.Item, 1m, 10m), Line(m.Service, 1m, 0m)), "kim", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.PriceCode && (int)e.Args[0] == 2);
        (await CountAsync("SELECT count(*) FROM sd_sales_invoice WHERE customer_id = @Id", m.Customer)).Should().Be(0);

        var cm = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 10m)), "kim", None);
        var badUpdate = () => Service.UpdateAsync(cm.Id, Saved(cm, Keep(cm.Lines[0]), Line(m.Kit, 1m, 5m)), "kim", None);

        (await badUpdate.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.ItemTypeCode);
        (await Service.GetAsync(cm.Id, None)).Should().BeEquivalentTo(cm);
    }

    [DatabaseFact, Trait("Id", "SD-UC-004-T04"), Trait("Id", "SD-UT-212")]
    public async Task StaleUpdatedAt_Is409_AnotherCustomerIsRefused_AndALineOfAnotherCreditMemoIsStale()
    {
        var m = await MastersAsync();
        var other = await MastersAsync();
        var cm = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 10m)), "kim", None);
        var otherCm = await Service.CreateAsync(Request(other, Line(other.Item, 1m, 10m)), "kim", None);
        var saved = await Service.UpdateAsync(cm.Id, Saved(cm, Keep(cm.Lines[0])) with { Remarks = "x" }, "kim", None);

        var stale = () => Service.UpdateAsync(cm.Id, Saved(cm, Keep(cm.Lines[0])), "kim", None);
        var staleDelete = () => Service.DeleteAsync(cm.Id, cm.UpdatedAt, "kim", None);
        var customer = () => Service.UpdateAsync(cm.Id, Saved(saved, Keep(saved.Lines[0])) with { CustomerId = other.Customer }, "kim", None);
        var foreignLine = () => Service.UpdateAsync(cm.Id, Saved(saved, Keep(otherCm.Lines[0])), "kim", None);

        await stale.Should().ThrowAsync<ConcurrencyException>();
        await staleDelete.Should().ThrowAsync<ConcurrencyException>();
        (await customer.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.CustomerLockedCode);
        await foreignLine.Should().ThrowAsync<ConcurrencyException>();
    }

    [DatabaseFact, Trait("Id", "SD-UT-203"), Trait("Id", "SD-UT-204")]
    public async Task AnAppliedCreditMemo_ShowsItsStatus_AndCanNeitherChangeNorBeDeleted()
    {
        var m = await MastersAsync();
        var cm = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 100m)), "kim", None);
        // Part of it is applied to an invoice (SD-037 writes this); the balance moves toward 0
        await ExecuteAsync("UPDATE sd_sales_invoice SET bal_amt = -40 WHERE id = @Id", cm.Id);

        var applied = await Service.GetAsync(cm.Id, None);
        var update = () => Service.UpdateAsync(cm.Id, Saved(applied, Keep(applied.Lines[0])), "kim", None);
        var delete = () => Service.DeleteAsync(cm.Id, applied.UpdatedAt, "kim", None);

        (applied.Status, applied.Applied, applied.BalAmt).Should().Be(("PA", true, 40m));
        (await update.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.LockedCode && (string)e.Args[0] == cm.DnNo);
        (await delete.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.LockedCode);
    }

    [DatabaseFact, Trait("Id", "SD-UT-203"), Trait("Id", "SD-UT-120")]
    public async Task ACancellationCreditMemo_IsLocked_AndEachApiReadsItsOwnTypeOnly()
    {
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, m.Main, 2m);
        var so = await OrderAsync(m, 2m, 100m);
        var invoice = await Invoices.CreateAsync(InvoiceRequest(m, so), "kim", None);
        var cancel = await Invoices.CancelUnshippedAsync(
            invoice.Id, new CancelUnshippedRequest(CmDt, null, [new(invoice.Lines[0].Id, 1m)], invoice.UpdatedAt), "kim", None);

        var cm = await Service.GetAsync(cancel.CreditMemoId, None);
        var update = () => Service.UpdateAsync(cm.Id, Saved(cm, Keep(cm.Lines[0])), "kim", None);
        var delete = () => Service.DeleteAsync(cm.Id, cm.UpdatedAt, "kim", None);
        var invoiceAsCreditMemo = () => Service.GetAsync(invoice.Id, None);
        var creditMemoAsInvoice = () => Invoices.GetAsync(cm.Id, None);

        (cm.DnNo, cm.MadeByDocument, cm.OriginalDnNo, cm.TotDnAmt).Should().Be((cancel.CmNo, true, invoice.DnNo, 100m));
        (await update.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.LockedCode);
        (await delete.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.LockedCode);
        await invoiceAsCreditMemo.Should().ThrowAsync<NotFoundException>();
        await creditMemoAsInvoice.Should().ThrowAsync<NotFoundException>();
        (await Service.SearchAsync(new(invoice.DnNo, null, null, null), None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "SD-UT-201"), Trait("Id", "SD-UT-202"), Trait("Id", "SD-UT-207")]
    public async Task Create_RefusesQtyNotAboveZero_PriceZero_AKit_AndAMissingRep()
    {
        var m = await MastersAsync();

        var qty = () => Service.CreateAsync(Request(m, Line(m.Item, -1m, 10m)), "kim", None);
        var price = () => Service.CreateAsync(Request(m, Line(m.Item, 1m, 0m)), "kim", None);
        var kit = () => Service.CreateAsync(Request(m, Line(m.Kit, 1m, 10m)), "kim", None);
        await ExecuteAsync("UPDATE bc_customer SET rep = NULL WHERE id = @Id", m.Customer);
        var rep = () => Service.CreateAsync(Request(m, Line(m.Item, 1m, 10m)) with { Rep = null }, "kim", None);

        (await qty.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.QtyCode);
        (await price.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.PriceCode);
        (await kit.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.ItemTypeCode && (string)e.Args[1] == "K" + m.Key);
        (await rep.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.RequiredCode && (string)e.Args[0] == "rep");
    }

    [DatabaseFact, Trait("Id", "SD-UT-203")]
    public async Task AVoidCreditMemo_CanNeitherChangeNorBeDeleted_AndStaysVoid()
    {
        var m = await MastersAsync();
        var cm = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 100m)), "kim", None);
        // A void Credit Memo (migrated, or left by a voided return) has total = balance = 0, like a void invoice
        await ExecuteAsync(
            """
            UPDATE sd_sales_invoice SET status = 'VO', supply_amt = 0, tax_amt = 0, tot_dn_amt = 0, bal_amt = 0, tot_base_amt = 0 WHERE id = @Id;
            UPDATE sd_sales_invoice_line SET dn_qty = 0, dn_amt = 0, supply_amt = 0, tax_amt = 0 WHERE sales_invoice_id = @Id;
            """,
            cm.Id);

        var voided = await Service.GetAsync(cm.Id, None);
        var update = () => Service.UpdateAsync(cm.Id, Saved(voided, Line(m.Item, 1m, 100m)), "kim", None);
        var delete = () => Service.DeleteAsync(cm.Id, voided.UpdatedAt, "kim", None);

        voided.Status.Should().Be("VO");
        (await update.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.LockedCode && (string)e.Args[0] == cm.DnNo);
        (await delete.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.LockedCode);
        (await StoredAsync(cm.Id)).Should().Be(("CM", "VO", 0m, 0m, 0m, 0m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-211")]
    public async Task Update_RefusesTheSameSavedLineTwice_NoLines_AndAMissingUpdatedAt()
    {
        var m = await MastersAsync();
        var cm = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 10m)), "kim", None);

        var twice = () => Service.UpdateAsync(cm.Id, Saved(cm, Keep(cm.Lines[0]), Keep(cm.Lines[0])), "kim", None);
        var noLines = () => Service.UpdateAsync(cm.Id, Saved(cm) with { Lines = null! }, "kim", None);
        var noStamp = () => Service.UpdateAsync(cm.Id, Saved(cm, Keep(cm.Lines[0])) with { UpdatedAt = null }, "kim", None);

        await twice.Should().ThrowAsync<ConcurrencyException>();
        (await noLines.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.RequiredCode && (string)e.Args[0] == "lines");
        await noStamp.Should().ThrowAsync<ConcurrencyException>();
        (await Service.GetAsync(cm.Id, None)).Should().BeEquivalentTo(cm);
    }

    [DatabaseFact, Trait("Id", "SD-UT-213"), Trait("Rule", "SD-BR-213")]
    public async Task Update_MovesTheDateWithinItsMonth_ButNotToAnotherMonth()
    {
        var m = await MastersAsync();
        var cm = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 10m)), "kim", None);

        var sameMonth = await Service.UpdateAsync(cm.Id, Saved(cm, Keep(cm.Lines[0])) with { DnDt = new DateOnly(2026, 11, 30) }, "kim", None);
        var nextMonth = () => Service.UpdateAsync(
            cm.Id, Saved(sameMonth, Keep(sameMonth.Lines[0])) with { DnDt = new DateOnly(2026, 12, 1) }, "kim", None);

        (sameMonth.DnNo, sameMonth.DnDt).Should().Be((cm.DnNo, new DateOnly(2026, 11, 30)));
        (await nextMonth.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.MonthLockedCode && (string)e.Args[0] == cm.DnNo);
        (await Service.GetAsync(cm.Id, None)).DnDt.Should().Be(new DateOnly(2026, 11, 30));
    }

    [DatabaseFact, Trait("Id", "SD-UT-214"), Trait("Rule", "SD-BR-214")]
    public async Task AMigratedCreditMemoThatTookStockBack_IsReadOnly()
    {
        var m = await MastersAsync();
        var cm = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 100m)), "kim", None);
        var open = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 100m)), "kim", None);
        // A migrated Credit Memo keeps restock = true on the lines that took stock back (SD-BR-205)
        await ExecuteAsync("UPDATE sd_sales_invoice_line SET restock = true WHERE sales_invoice_id = @Id", cm.Id);

        var restocked = await Service.GetAsync(cm.Id, None);
        var update = () => Service.UpdateAsync(cm.Id, Saved(restocked, Keep(restocked.Lines[0])), "kim", None);
        var delete = () => Service.DeleteAsync(cm.Id, restocked.UpdatedAt, "kim", None);

        (restocked.Restocked, open.Restocked).Should().Be((true, false));
        (await update.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == CreditMemoRules.RestockedCode && (string)e.Args[0] == cm.DnNo);
        (await delete.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.RestockedCode);
        (await Service.GetAsync(cm.Id, None)).Should().BeEquivalentTo(restocked);
    }

    [DatabaseFact, Trait("Id", "SD-UT-215"), Trait("Rule", "SD-BR-215"), Trait("Rule", "SD-BR-202")]
    public async Task Save_NeedsALine_AndATotalAboveZero_ANegativePriceLineOnlyWithinIt()
    {
        var m = await MastersAsync();

        var noLines = () => Service.CreateAsync(Request(m), "kim", None);
        var negative = () => Service.CreateAsync(Request(m, Line(m.Service, 1m, -30m, m.NoTax)), "kim", None);
        var zero = () => Service.CreateAsync(Request(m, Line(m.Service, 1m, 30m, m.NoTax), Line(m.Service, 1m, -30m, m.NoTax)), "kim", None);
        var cm = await Service.CreateAsync(Request(m, Line(m.Service, 1m, 50m, m.NoTax), Line(m.Service, 1m, -20m, m.NoTax)), "kim", None);
        var emptied = () => Service.UpdateAsync(cm.Id, Saved(cm), "kim", None);
        var belowZero = () => Service.UpdateAsync(cm.Id, Saved(cm, Keep(cm.Lines[0]) with { DnPrc = 10m }, Keep(cm.Lines[1])), "kim", None);

        (await noLines.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.TotalCode);
        (await negative.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.TotalCode);
        (await zero.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.TotalCode);
        (cm.TotDnAmt, cm.Lines[1].DnPrc, cm.Lines[1].DnAmt).Should().Be((30m, -20m, -20m));
        (await StoredAsync(cm.Id)).TotDnAmt.Should().Be(-30m);
        (await emptied.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.TotalCode);
        (await belowZero.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.TotalCode);
        (await Service.GetAsync(cm.Id, None)).Should().BeEquivalentTo(cm);
        (await CountAsync("SELECT count(*) FROM sd_sales_invoice WHERE customer_id = @Id", m.Customer)).Should().Be(1);
    }

    [DatabaseFact]
    public async Task Search_ByPartOfTheCustomerName_IgnoringCase()
    {
        var m = await MastersAsync();
        var other = await MastersAsync();
        var cm = await Service.CreateAsync(Request(m, Line(m.Item, 1m, 10m)), "kim", None);
        await Service.CreateAsync(Request(other, Line(other.Item, 1m, 10m)), "kim", None);

        // The customer is named "Customer <key>"; the key is matched in lower case, and a LIKE wildcard is taken as a character
        var found = await Service.SearchAsync(new(null, null, null, null, "tomer " + m.Key.ToLowerInvariant()), None);
        var wildcard = await Service.SearchAsync(new(null, null, null, null, "%" + m.Key), None);

        found.Should().ContainSingle().Which.Should().Match<CreditMemoSummaryDto>(s => s.Id == cm.Id && s.CustomerName == "Customer " + m.Key);
        wildcard.Should().BeEmpty();
    }

    [DatabaseFact, Trait("Rule", "BC-BR-412")]
    public async Task Create_RefusesACustomerRepNotInUse_ABaseCurrencyRateOtherThanOne_AndAnUnknownCustomer()
    {
        var m = await MastersAsync();

        var baseRate = () => Service.CreateAsync(Request(m, Line(m.Item, 1m, 10m)) with { ExchangeRate = 2m }, "kim", None);
        var customer = () => Service.CreateAsync(Request(m, Line(m.Item, 1m, 10m)) with { CustomerId = -1 }, "kim", None);
        // The customer's rep stands in when the request has none; a code not in use is refused like a requested one
        await ExecuteAsync("UPDATE bc_customer SET rep = 'NOT_A_REP' WHERE id = @Id", m.Customer);
        var rep = () => Service.CreateAsync(Request(m, Line(m.Item, 1m, 10m)) with { Rep = null }, "kim", None);

        (await baseRate.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesOrderEntryRules.CurrencyCode);
        (await customer.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CreditMemoRules.NotFoundCode);
        (await rep.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == CodeMessages.InvalidCode && (string)e.Args[1] == "NOT_A_REP");
        (await Service.SearchAsync(new(null, m.Customer, null, null), None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "SD-UT-231"), Trait("Id", "BC-UT-425"), Trait("Rule", "BC-BR-425")]
    public async Task ACreditMemo_TakesTheCustomersCurrency_AndCountsForTheDocumentCurrencies()
    {
        var m = await MastersAsync();
        await ExecuteAsync("UPDATE bc_customer SET currency_code = 'KRW' WHERE id = @Id", m.Customer);

        var cm = await Service.CreateAsync(Request(m, Line(m.Service, 1m, 30000m, m.NoTax)) with { ExchangeRate = 1300m }, "kim", None);

        (cm.CurrencyCode, cm.ExchangeRate, cm.TotDnAmt, cm.TotBaseAmt).Should().Be(("KRW", 1300m, 30000m, 39000000m));
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        (await db.Get<ILocalizationSettingRepository>().FindDocumentCurrenciesAsync(DecimalModule.Sd, false, db.Company.CompanyId, uow.Transaction, None))
            .Should().Contain("KRW");
    }

    [DatabaseFact, Trait("Id", "SD-UT-232")]
    public async Task Print_CreditMemoPdf_AndTheAmendedTaxInvoice_OnlyInKr_ForABusinessCustomer()
    {
        var business = await MastersAsync();
        var individual = await MastersAsync();
        await ExecuteAsync(
            "UPDATE bc_customer SET tax_party_type = 'BUSINESS', business_reg_no = '1234567890', ceo_name = 'Demo Ceo' WHERE id = @Id", business.Customer);
        await ExecuteAsync("UPDATE bc_customer SET tax_party_type = 'INDIVIDUAL' WHERE id = @Id", individual.Customer);
        await ExecuteAsync(
            "UPDATE bc_business_place SET business_reg_no = '9876543210', ceo_name = 'Demo Owner' WHERE is_default AND id > @Id", 0);
        var toBusiness = await Service.CreateAsync(Request(business, Line(business.Item, 1m, 100m)), "kim", None);
        var toIndividual = await Service.CreateAsync(Request(individual, Line(individual.Item, 1m, 100m)), "kim", None);

        var pdf = await Print.CreditMemoPdfAsync(toBusiness.Id, CultureInfo.InvariantCulture, None);
        var outsideKr = () => Print.TaxInvoicePdfAsync(toBusiness.Id, CultureInfo.InvariantCulture, None);
        (pdf.FileName, pdf.ContentType).Should().Be((toBusiness.DnNo + ".pdf", SalesInvoicePrintService.PdfType));
        await outsideKr.Should().ThrowAsync<NotFoundException>("a US company has no tax invoice");

        await ExecuteAsync("UPDATE bc_company SET country_code = 'KR' WHERE id > @Id", 0);
        try
        {
            FakeDocument.LastTaxInvoice = null;
            var file = await Print.TaxInvoicePdfAsync(toBusiness.Id, CultureInfo.InvariantCulture, None);
            var refused = () => Print.TaxInvoicePdfAsync(toIndividual.Id, CultureInfo.InvariantCulture, None);

            (file.FileName, file.ContentType).Should().Be((toBusiness.DnNo + "-tax-invoice.pdf", SalesInvoicePrintService.PdfType));
            var print = FakeDocument.LastTaxInvoice!;
            (print.Amended, print.OriginalDnNo, print.Invoice.DnNo).Should().Be((true, null, toBusiness.DnNo));
            (print.Invoice.SupplyAmt, print.Invoice.TaxAmt, print.Invoice.TotDnAmt).Should().Be((-100m, -10m, -110m));
            print.Invoice.Lines.Select(l => (l.DnQty, l.SupplyAmt, l.TaxAmt)).Should().Equal((-1m, -100m, -10m));
            (await refused.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesInvoiceRules.TaxInvoiceCode);
        }
        finally
        {
            await ExecuteAsync("UPDATE bc_company SET country_code = 'US' WHERE id > @Id", 0);
        }
    }

    private static SaveCreditMemoRequest Request(Masters m, params SaveCreditMemoLineRequest[] lines) =>
        new(m.Customer, CmDt, "DEMO_A", null, null, lines, null);

    // A PUT sends the header as the screen shows it
    private static SaveCreditMemoRequest Saved(CreditMemoDto d, params SaveCreditMemoLineRequest[] lines) =>
        new(d.CustomerId, d.DnDt, d.Rep, d.Remarks, d.Reasons, lines, d.UpdatedAt);

    private static SaveCreditMemoLineRequest Line(long item, decimal qty, decimal price, long? taxCode = null) =>
        new(null, item, null, qty, price, taxCode);

    private static SaveCreditMemoLineRequest Keep(CreditMemoLineDto l) => new(l.Id, l.ItemId, l.ItemName, l.DnQty, l.DnPrc, l.TaxCodeId);

    private static SaveSalesInvoiceRequest InvoiceRequest(Masters m, long orderLine) =>
        new(m.Customer, CmDt, null, null, null, null, "DEMO_A", null, null, null, "Ship " + m.Key, "1 Main St", null, "Dallas", "TX", "75001",
            "USA", null, null, null, [new(null, 0, null, 2m, null, null, null, null, null, null, null, orderLine)], null, UpdateCustomerShipTo: false);

    private sealed record Masters(string Key, long Customer, long Item, long Service, long Kit, long Main, long Vat10, long NoTax);

    // A USD BILL_THEN_SHIP customer with a 10% VAT default tax code and an address, an inventory item, a service and a Kit; rep DEMO_A
    private async Task<Masters> MastersAsync()
    {
        var key = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(
            """
            UPDATE mm_inventory_setting SET negative_stock_mode = 'DENY';
            INSERT INTO sys_code_minor (major_id, minor_code, sort_order, created_by, updated_by)
            SELECT m.id, 'DEMO_A', 1, 't', 't' FROM sys_code_major m
            WHERE m.major_code = 'SALES_REP' AND NOT EXISTS (SELECT 1 FROM sys_code_minor n WHERE n.major_id = m.id AND n.minor_code = 'DEMO_A');
            """);
        var ids = await connection.QuerySingleAsync<(long Vat10, long NoTax, long Customer, long Item, long Service, long Kit, long Main)>(
            """
            WITH t AS (INSERT INTO bc_tax_code (tax_code, tax_kind, rate, created_by, updated_by)
                       VALUES ('V' || @Key, 'VAT_STANDARD', 10, 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_customer (c_name, terms, billing_flow, currency_code, tax_code_id, rep, city, zip_code, created_by, updated_by)
                       SELECT 'Customer ' || @Key, 'NET_30', 'BILL_THEN_SHIP', 'USD', id, 'DEMO_A', 'Dallas', '75001', 't', 't' FROM t RETURNING id),
                 i AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('I' || @Key, 'Bolt', 'INVENTORY', 't', 't') RETURNING id),
                 s AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('S' || @Key, 'Freight', 'SERVICE', 't', 't') RETURNING id),
                 k AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('K' || @Key, 'Kit', 'KIT', 't', 't') RETURNING id)
            SELECT (SELECT id FROM t), (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE'), (SELECT id FROM c), (SELECT id FROM i),
                   (SELECT id FROM s), (SELECT id FROM k), (SELECT id FROM bc_warehouse WHERE is_default)
            """,
            new { Key = key });
        return new Masters(key, ids.Customer, ids.Item, ids.Service, ids.Kit, ids.Main, ids.Vat10, ids.NoTax);
    }

    // A USD BILL_THEN_SHIP order of the customer with one line of the item, without discount or tax; the order line id
    private async Task<long> OrderAsync(Masters m, decimal qty, decimal price)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.QuerySingleAsync<long>(
            """
            WITH o AS (INSERT INTO sd_sales_order (so_no, status, customer_id, so_dt, due_dt, currency_code, exchange_rate, billing_flow, rep, terms,
                                                   business_place_id, created_by, updated_by)
                       SELECT @SoNo, 'SO', @Customer, @Dt, @Dt, 'USD', 1, 'BILL_THEN_SHIP', 'DEMO_A', 'NET_30', id, 't', 't'
                       FROM bc_business_place WHERE is_default RETURNING id)
            INSERT INTO sd_sales_order_line (sales_order_id, seq, item_id, so_qty, so_prc, so_amt, dc_rate, tax_code_id, dn_qty, created_by, updated_by)
            SELECT id, 1, @Item, @Qty, @Price, @Qty * @Price, 0, @NoTax, 0, 't', 't' FROM o RETURNING id
            """,
            new { SoNo = "SO" + m.Key, m.Customer, Dt = CmDt, m.Item, Qty = qty, Price = price, m.NoTax });
    }

    private async Task ReceiveAsync(long item, long warehouse, decimal qty)
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        await Inventory.PostAsync([new StockMovementRequest("GR", CmDt, item, warehouse, qty, 50m, "GR-TEST", 1)], "kim", uow.Transaction, None);
        await uow.CommitAsync(None);
    }

    private async Task<(string Type, string Status, decimal SupplyAmt, decimal TaxAmt, decimal TotDnAmt, decimal BalAmt)> StoredAsync(long id) =>
        (await QueryAsync<(string, string, decimal, decimal, decimal, decimal)>(
            "SELECT type, status, supply_amt, tax_amt, tot_dn_amt, bal_amt FROM sd_sales_invoice WHERE id = @Id", new { Id = id }))
        .Single();

    private async Task<List<(decimal Qty, decimal Prc, decimal Amt, decimal Supply, decimal Tax, bool Restock)>> StoredLinesAsync(long id) =>
        await QueryAsync<(decimal, decimal, decimal, decimal, decimal, bool)>(
            "SELECT dn_qty, dn_prc, dn_amt, supply_amt, tax_amt, restock FROM sd_sales_invoice_line WHERE sales_invoice_id = @Id ORDER BY seq",
            new { Id = id });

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

    [GeneratedRegex(@"^CM2611\d{6}$")]
    private static partial Regex CreditMemoNumber();

    // The PDFs themselves are tested in CreditMemoDocumentTests; here only what is printed
    private sealed class FakeDocument : ICreditMemoDocument, ISalesInvoiceDocument
    {
        public static TaxInvoicePrint? LastTaxInvoice { get; set; }

        public Task<byte[]> CreditMemoPdfAsync(CreditMemoPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
            Task.FromResult<byte[]>([1]);

        public Task<byte[]> SalesInvoicePdfAsync(SalesInvoicePrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken) =>
            Task.FromResult<byte[]>([1]);

        public Task<byte[]> TaxInvoicePdfAsync(TaxInvoicePrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken)
        {
            LastTaxInvoice = print;
            return Task.FromResult<byte[]>([1]);
        }
    }

    private sealed class FixedClock : IBusinessClock
    {
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => CmDt;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }
}
