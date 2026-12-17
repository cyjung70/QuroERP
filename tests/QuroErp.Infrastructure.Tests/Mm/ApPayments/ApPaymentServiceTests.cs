using System.Text.RegularExpressions;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Common.Confirm;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.ApPayments;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.SupplierInvoices;
using QuroErp.Contracts.Mm.ApPayments;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.ApPayments;
using QuroErp.Domain.Mm.SupplierInvoices;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Validation;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.ApPayments;

/// <summary>Own schema for payment tests: the services commit, so their rows must not reach other test classes.</summary>
[CollectionDefinition(Name)]
public sealed class ApPaymentSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "ApPaymentSchema";
}

/// <summary>
/// ApPaymentService with the Dapper repositories on real PostgreSQL (MM-UC-020 test scenarios). Without a company the base
/// currency is USD. Each test makes its own vendor and supplier invoices; payments are dated <see cref="Day"/>.
/// </summary>
[Collection(ApPaymentSchemaDefinition.Name)]
public partial class ApPaymentServiceTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 12, 4);

    private ApPaymentService Service => new(
        db.Get<IApPaymentRepository>(), db.Get<ICodeRepository>(), db.Get<ILocalizationRepository>(), db.Get<IExchangeRateRepository>(),
        db.Get<IBusinessPlaceRepository>(), new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        db.Get<IUnitOfWorkFactory>(), db.Company, db.Publisher(), db.Get<IDocumentConfirmRepository>());

    private SupplierInvoiceService Invoices => new(
        db.Get<ISupplierInvoiceRepository>(), db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company),
        db.Get<ILocalizationRepository>(), db.Get<IExchangeRateRepository>(), db.Get<IBusinessPlaceRepository>(),
        new InventoryService(
            db.Get<IInventoryRepository>(), db.Get<IInventorySettingRepository>(), db.Get<ISetComponentRepository>(),
            new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), db.Get<ICompanyReferenceRepository>(), db.Company),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), new SystemClock(), db.Get<IUnitOfWorkFactory>(), db.Company, db.Publisher(), db.CodeExistence(), db.Get<IDocumentConfirmRepository>());

    [DatabaseFact, Trait("Id", "MM-UC-020-T01"), Trait("Id", "MM-UT-951"), Trait("Id", "MM-UT-955"), Trait("Id", "MM-UT-962")]
    public async Task TwoInvoices_PaidInParts_UpdateTheirBalanceAndStatus()
    {
        var vendor = await VendorAsync();
        var a = await InvoiceAsync(vendor, 100m);
        var b = await InvoiceAsync(vendor, 50m);

        var first = await Service.CreateAsync(Request(vendor, 100m, Line(a, 40m), Line(b, 50m)), "kim", None);
        var second = await Service.CreateAsync(Request(vendor, 60m, Line(a, 60m)), "kim", None);

        Number().IsMatch(first.ClsApNo).Should().BeTrue(first.ClsApNo);
        (first.PayMethod, first.CurrencyCode, first.ExchangeRate, first.TotalAmt, first.UnappliedAmt)
            .Should().Be(("WIRE_TRANSFER", "USD", 1m, 90m, 10m));
        first.Lines.Select(l => (l.Seq, l.SupplierInvoiceId, l.ClsAmt)).Should().Equal((1, a, 40m), (2, b, 50m));
        second.ClsApNo.Should().NotBe(first.ClsApNo);
        (await InvoiceStateAsync(a)).Should().Be((100m, 0m, SupplierInvoiceStatus.Closed));
        (await InvoiceStateAsync(b)).Should().Be((50m, 0m, SupplierInvoiceStatus.Closed));
        (await Service.SearchAsync(new(first.ClsApNo[..6], vendor, Day, Day), None)).Select(p => p.Id).Should().Contain([first.Id, second.Id]);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T02"), Trait("Id", "MM-UT-954"), Trait("Id", "MM-UT-957")]
    public async Task AnInvoiceAndADebitMemo_OnOnePayment_Total70()
    {
        var vendor = await VendorAsync();
        var invoice = await InvoiceAsync(vendor, 100m);
        var memo = await InvoiceAsync(vendor, -30m, SupplierInvoiceType.DebitMemo);

        var payment = await Service.CreateAsync(Request(vendor, 70m, Line(invoice, 100m), Line(memo, -30m)), "kim", None);

        (payment.TotalAmt, payment.UnappliedAmt).Should().Be((70m, 0m));
        (await InvoiceStateAsync(memo)).Should().Be((-30m, 0m, SupplierInvoiceStatus.Closed));
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T03"), Trait("Id", "MM-UT-958")]
    public async Task AnInvoiceOffsetByAnEqualDebitMemo_SavesWithPaymentAmount0()
    {
        var vendor = await VendorAsync();
        var invoice = await InvoiceAsync(vendor, 30m);
        var memo = await InvoiceAsync(vendor, -30m, SupplierInvoiceType.DebitMemo);

        var payment = await Service.CreateAsync(Request(vendor, 0m, Line(invoice, 30m), Line(memo, -30m)), "kim", None);

        (payment.PayAmt, payment.TotalAmt).Should().Be((0m, 0m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T04"), Trait("Id", "MM-UT-953")]
    public async Task AnInvoiceOfAnotherVendor_IsRefused()
    {
        var vendor = await VendorAsync();
        var other = await InvoiceAsync(await VendorAsync(), 100m);

        (await RefusedAsync(Request(vendor, 10m, Line(other, 10m)))).Should().Be(ApPaymentRules.InvoiceCode);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T05"), Trait("Id", "MM-UT-954")]
    public async Task AnAmountOf0_OrWithTheOtherSign_IsRefused()
    {
        var vendor = await VendorAsync();
        var invoice = await InvoiceAsync(vendor, 100m);

        (await RefusedAsync(Request(vendor, 10m, Line(invoice, 0m)))).Should().Be(ApPaymentRules.AmountCode);
        (await RefusedAsync(Request(vendor, 10m, Line(invoice, -10m)))).Should().Be(ApPaymentRules.AmountCode);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T06"), Trait("Id", "MM-UT-955")]
    public async Task AnAmountAboveTheBalance_SavesNothing()
    {
        var vendor = await VendorAsync();
        var a = await InvoiceAsync(vendor, 100m);
        var b = await InvoiceAsync(vendor, 50m);

        (await RefusedAsync(Request(vendor, 200m, Line(a, 100m), Line(b, 51m)))).Should().Be(ApPaymentRules.BalanceCode);

        (await InvoiceStateAsync(a)).Should().Be((0m, 100m, SupplierInvoiceStatus.Open));
        (await CountAsync("SELECT count(*) FROM mm_ap_payment WHERE vendor_id = @Id", vendor)).Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T07"), Trait("Id", "MM-UT-957")]
    public async Task OnlyADebitMemo_IsRefused()
    {
        var vendor = await VendorAsync();
        var memo = await InvoiceAsync(vendor, -30m, SupplierInvoiceType.DebitMemo);

        (await RefusedAsync(Request(vendor, 0m, Line(memo, -30m)))).Should().Be(ApPaymentRules.TotalCode);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T08"), Trait("Id", "MM-UT-956")]
    public async Task ASavedLine_CannotBeChanged()
    {
        var vendor = await VendorAsync();
        var invoice = await InvoiceAsync(vendor, 100m);
        var payment = await Service.CreateAsync(Request(vendor, 100m, Line(invoice, 40m)), "kim", None);

        var change = () => Service.UpdateAsync(
            payment.Id, Request(vendor, 100m, new SaveApPaymentLineRequest(payment.Lines[0].Id, invoice, 50m)) with { UpdatedAt = payment.UpdatedAt },
            "kim", None);

        (await change.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(ApPaymentRules.SavedLineCode);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T09"), Trait("Id", "MM-UT-959"), Trait("Id", "MM-UT-963")]
    public async Task DeletingALineOrThePayment_GivesTheBalanceBack()
    {
        var vendor = await VendorAsync();
        var a = await InvoiceAsync(vendor, 100m);
        var b = await InvoiceAsync(vendor, 50m);
        var c = await InvoiceAsync(vendor, 20m);
        var payment = await Service.CreateAsync(Request(vendor, 150m, Line(a, 100m), Line(b, 50m)), "kim", None);

        var changed = await Service.UpdateAsync(
            payment.Id, Request(vendor, 150m, Keep(payment.Lines[0]), Line(c, 20m)) with { UpdatedAt = payment.UpdatedAt }, "kim", None);

        changed.Lines.Select(l => (l.Seq, l.SupplierInvoiceId)).Should().Equal((1, a), (3, c));
        (await InvoiceStateAsync(b)).Should().Be((0m, 50m, SupplierInvoiceStatus.Open));
        (await InvoiceStateAsync(c)).Should().Be((20m, 0m, SupplierInvoiceStatus.Closed));

        await Service.DeleteAsync(payment.Id, changed.UpdatedAt, "kim", None);

        (await InvoiceStateAsync(a)).Should().Be((0m, 100m, SupplierInvoiceStatus.Open));
        (await InvoiceStateAsync(c)).Should().Be((0m, 20m, SupplierInvoiceStatus.Open));
        (await CountAsync("SELECT count(*) FROM mm_ap_clear WHERE ap_payment_id = @Id", payment.Id)).Should().Be(0);
        var read = () => Service.GetAsync(payment.Id, None);
        await read.Should().ThrowAsync<NotFoundException>();
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T10"), Trait("Id", "MM-UT-957")]
    public async Task TheTotal_IsTheLineSum_NotARequestValue()
    {
        var vendor = await VendorAsync();
        var a = await InvoiceAsync(vendor, 100m);
        var b = await InvoiceAsync(vendor, 50m);

        var payment = await Service.CreateAsync(Request(vendor, 100.004m, Line(a, 60m), Line(b, 25.555m)), "kim", None);

        // BC-BR-421: amounts in the currency's decimals
        (payment.PayAmt, payment.TotalAmt, payment.UnappliedAmt).Should().Be((100m, 85.56m, 14.44m));
        (await CountAsync("SELECT count(*) FROM mm_ap_payment WHERE id = @Id AND total_amt = 85.56", payment.Id)).Should().Be(1);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T11"), Trait("Id", "MM-UT-958")]
    public async Task ATotalAboveThePaymentAmount_IsRefused_AlsoWhenTheAmountGoesDown()
    {
        var vendor = await VendorAsync();
        var invoice = await InvoiceAsync(vendor, 100m);
        var payment = await Service.CreateAsync(Request(vendor, 80m, Line(invoice, 80m)), "kim", None);

        (await RefusedAsync(Request(vendor, 50m, Line(await InvoiceAsync(vendor, 60m), 60m)))).Should().Be(ApPaymentRules.PayAmtCode);
        var lower = () => Service.UpdateAsync(
            payment.Id, Request(vendor, 70m, Keep(payment.Lines[0])) with { UpdatedAt = payment.UpdatedAt }, "kim", None);
        (await lower.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(ApPaymentRules.PayAmtCode);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T12"), Trait("Id", "MM-UT-966")]
    public async Task TheVendorOfASavedPayment_CannotChange()
    {
        var vendor = await VendorAsync();
        var other = await VendorAsync();
        var payment = await Service.CreateAsync(Request(vendor, 10m), "kim", None);

        var change = () => Service.UpdateAsync(payment.Id, Request(other, 10m) with { UpdatedAt = payment.UpdatedAt }, "kim", None);

        (await change.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(ApPaymentRules.VendorLockedCode);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T13"), Trait("Id", "MM-UT-960")]
    public async Task ANewPaymentDate_MovesTheLineDates()
    {
        var vendor = await VendorAsync();
        var invoice = await InvoiceAsync(vendor, 100m);
        var payment = await Service.CreateAsync(Request(vendor, 40m, Line(invoice, 40m)), "kim", None);

        var moved = await Service.UpdateAsync(
            payment.Id, Request(vendor, 40m, Keep(payment.Lines[0])) with { ClsDt = Day.AddDays(3), UpdatedAt = payment.UpdatedAt }, "kim", None);

        moved.ClsDt.Should().Be(Day.AddDays(3));
        (await CountAsync("SELECT count(*) FROM mm_ap_clear WHERE ap_payment_id = @Id AND cls_dt = '2026-12-07'", payment.Id)).Should().Be(1);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T14"), Trait("Id", "MM-UT-962"), Trait("Rule", "MM-BR-760")]
    public async Task AnInvoiceWithPaymentLines_IsLocked_UntilTheLinesAreDeleted()
    {
        var vendor = await VendorAsync();
        var invoice = await InvoiceAsync(vendor, 100m);
        var payment = await Service.CreateAsync(Request(vendor, 40m, Line(invoice, 40m)), "kim", None);
        var paid = await Invoices.GetAsync(invoice, None);

        var locked = () => Invoices.DeleteAsync(invoice, paid.UpdatedAt, "kim", None);
        (await locked.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SupplierInvoiceRules.LockedCode);

        await Service.UpdateAsync(payment.Id, Request(vendor, 40m) with { UpdatedAt = payment.UpdatedAt }, "kim", None);
        var open = await Invoices.GetAsync(invoice, None);
        await Invoices.DeleteAsync(invoice, open.UpdatedAt, "kim", None);

        (open.ClsAmt, open.Status).Should().Be((0m, SupplierInvoiceStatus.Open));
        (await CountAsync("SELECT count(*) FROM mm_supplier_invoice WHERE id = @Id", invoice)).Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T15"), Trait("Id", "MM-UT-961"), Trait("Id", "MM-UT-964")]
    public async Task OpenInvoices_AreTheVendorsInvoicesAndDebitMemosWithABalance_ByDueDate()
    {
        var vendor = await VendorAsync();
        var late = await InvoiceAsync(vendor, 100m, due: Day.AddDays(30));
        var early = await InvoiceAsync(vendor, 50m, due: Day.AddDays(10));
        var memo = await InvoiceAsync(vendor, -20m, SupplierInvoiceType.DebitMemo, due: Day.AddDays(20));
        await InvoiceAsync(vendor, 70m, status: SupplierInvoiceStatus.Void);
        await InvoiceAsync(vendor, 10m, currency: "EUR");
        var payment = await Service.CreateAsync(Request(vendor, 50m, Line(early, 50m)), "kim", None);
        await ExecuteAsync("UPDATE mm_supplier_invoice SET bal_amt = 50, status = 'PA' WHERE id = @Id", early);

        var open = await Service.OpenInvoicesAsync(vendor, "usd", null, None);
        var forPayment = await Service.OpenInvoicesAsync(vendor, "USD", payment.Id, None);

        open.Select(i => (i.SupplierInvoiceId, i.Type, i.BalAmt)).Should().Equal(
            (early, SupplierInvoiceType.Invoice, 50m), (memo, SupplierInvoiceType.DebitMemo, -20m), (late, SupplierInvoiceType.Invoice, 100m));
        forPayment.Select(i => i.SupplierInvoiceId).Should().Equal(memo, late);
        (await Service.OpenInvoicesAsync(vendor, null, null, None)).Should().HaveCount(4);
    }

    [DatabaseFact, Trait("Id", "MM-UC-020-T16"), Trait("Id", "MM-UT-955")]
    public async Task TwoPaymentsAtOnce_DoNotPayMoreThanTheBalance()
    {
        var vendor = await VendorAsync();
        var invoice = await InvoiceAsync(vendor, 100m);

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            try
            {
                await Service.CreateAsync(Request(vendor, 60m, Line(invoice, 60m)), "kim", None);
                return null;
            }
            catch (DomainException e)
            {
                return e.Code;
            }
        }));

        results.Should().BeEquivalentTo([null, ApPaymentRules.BalanceCode]);
        (await InvoiceStateAsync(invoice)).Should().Be((60m, 40m, SupplierInvoiceStatus.PartiallyPaid));
    }

    [DatabaseFact, Trait("Id", "MM-UT-952")]
    public async Task APaymentMethodNotInUse_IsRefused()
    {
        var vendor = await VendorAsync();

        (await RefusedAsync(Request(vendor, 10m) with { PayMethod = "BARTER" })).Should().Be(ApPaymentRules.RequiredCode);
        (await Service.CreateAsync(Request(vendor, 10m) with { PayMethod = "check" }, "kim", None)).PayMethod.Should().Be("CHECK");
    }

    [DatabaseFact, Trait("Id", "MM-UT-964")]
    public async Task TheCurrencyOfAPaymentWithLines_CannotChange()
    {
        var vendor = await VendorAsync();
        var invoice = await InvoiceAsync(vendor, 100m);
        var payment = await Service.CreateAsync(Request(vendor, 40m, Line(invoice, 40m)), "kim", None);

        var change = () => Service.UpdateAsync(
            payment.Id, Request(vendor, 40m, Keep(payment.Lines[0])) with { CurrencyCode = "EUR", ExchangeRate = 1.1m, UpdatedAt = payment.UpdatedAt },
            "kim", None);

        (await change.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(ApPaymentRules.CurrencyMismatchCode);
    }

    [DatabaseFact]
    public async Task StaleUpdatedAt_Is409()
    {
        var vendor = await VendorAsync();
        var payment = await Service.CreateAsync(Request(vendor, 10m), "kim", None);
        await Service.UpdateAsync(payment.Id, Request(vendor, 10m) with { Remarks = "x", UpdatedAt = payment.UpdatedAt }, "kim", None);

        var update = () => Service.UpdateAsync(payment.Id, Request(vendor, 10m) with { UpdatedAt = payment.UpdatedAt }, "kim", None);
        var delete = () => Service.DeleteAsync(payment.Id, payment.UpdatedAt, "kim", None);

        await update.Should().ThrowAsync<ConcurrencyException>();
        await delete.Should().ThrowAsync<ConcurrencyException>();
    }

    private static SaveApPaymentRequest Request(long vendor, decimal payAmt, params SaveApPaymentLineRequest[] lines) =>
        new(vendor, Day, "WIRE_TRANSFER", null, null, null, payAmt, null, lines, null);

    private static SaveApPaymentLineRequest Line(long invoice, decimal amount) => new(null, invoice, amount);

    private static SaveApPaymentLineRequest Keep(ApPaymentLineDto line) => new(line.Id, line.SupplierInvoiceId, line.ClsAmt);

    private async Task<string?> RefusedAsync(SaveApPaymentRequest request)
    {
        var create = () => Service.CreateAsync(request, "kim", None);
        return (await create.Should().ThrowAsync<DomainException>()).Which.Code;
    }

    // A USD vendor
    private async Task<long> VendorAsync()
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.ExecuteScalarAsync<long>(
            "INSERT INTO bc_vendor (v_name, currency_code, created_by, updated_by) VALUES ('Vendor ' || @Key, 'USD', 't', 't') RETURNING id",
            new { Key = Guid.NewGuid().ToString("N")[..8] });
    }

    // A supplier invoice (or Debit Memo, negative) with nothing paid
    private async Task<long> InvoiceAsync(
        long vendor, decimal total, string type = SupplierInvoiceType.Invoice, DateOnly? due = null, string status = SupplierInvoiceStatus.Open,
        string currency = "USD")
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.ExecuteScalarAsync<long>(
            """
            INSERT INTO mm_supplier_invoice (invoice_no, type, vendor_id, business_place_id, ref_no, invoice_dt, due_dt, currency_code,
                                             exchange_rate, supply_amt, tot_amt, tot_base_amt, bal_amt, status, created_by, updated_by)
            SELECT 'VI' || @Key, @Type, @Vendor, id, 'R' || @Key, @Day, @Due, @Currency, 1, @Total, @Total, @Total, @Total, @Status, 't', 't'
            FROM bc_business_place WHERE is_default
            RETURNING id
            """,
            new
            {
                Key = Guid.NewGuid().ToString("N")[..10],
                Type = type,
                Vendor = vendor,
                Day,
                Due = due ?? Day,
                Currency = currency,
                Total = total,
                Status = status,
            });
    }

    private async Task<(decimal ClsAmt, decimal BalAmt, string Status)> InvoiceStateAsync(long id)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.QuerySingleAsync<(decimal, decimal, string)>(
            "SELECT cls_amt, bal_amt, status FROM mm_supplier_invoice WHERE id = @Id", new { Id = id });
    }

    private async Task<int> CountAsync(string sql, long id)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.ExecuteScalarAsync<int>(sql, new { Id = id });
    }

    private async Task ExecuteAsync(string sql, long id)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(sql, new { Id = id });
    }

    private sealed class SystemClock : IBusinessClock
    {
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => Day;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }

    [GeneratedRegex(@"^CP2612\d{6}$")]
    private static partial Regex Number();
}
