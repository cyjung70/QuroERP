using System.Text.RegularExpressions;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.ArReceipts;
using QuroErp.Contracts.Sd.ArReceipts;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.ArReceipts;
using QuroErp.Domain.Sd.SalesInvoices;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.ArReceipts;

/// <summary>Own schema for receipt tests: the services commit, so their rows must not reach other test classes.</summary>
[CollectionDefinition(Name)]
public sealed class ArReceiptSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "ArReceiptSchema";
}

/// <summary>
/// ArReceiptService with the Dapper repositories on real PostgreSQL (SD-UC-029 test scenarios). The fixture company's base
/// currency is USD. Each test makes its own customer and sales invoices; receipts are dated <see cref="Day"/>.
/// </summary>
[Collection(ArReceiptSchemaDefinition.Name)]
public partial class ArReceiptServiceTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 12, 4);

    private ArReceiptService Service => For(db.Company);

    [DatabaseFact, Trait("Id", "SD-UC-029-T01"), Trait("Id", "SD-UT-701"), Trait("Id", "SD-UT-705"), Trait("Id", "SD-UT-712")]
    public async Task TwoInvoices_ReceivedInParts_UpdateTheirBalanceAndStatus()
    {
        var customer = await CustomerAsync();
        var a = await InvoiceAsync(customer, 100m);
        var b = await InvoiceAsync(customer, 50m);

        var first = await Service.CreateAsync(Request(customer, 100m, Line(a, 40m), Line(b, 50m)), "kim", None);
        var second = await Service.CreateAsync(Request(customer, 60m, Line(a, 60m)), "kim", None);

        Number().IsMatch(first.ClsArNo).Should().BeTrue(first.ClsArNo);
        (first.PayMethod, first.CurrencyCode, first.ExchangeRate, first.TotalAmt, first.UnappliedAmt)
            .Should().Be(("CHECK", "USD", 1m, 90m, 10m));
        first.Lines.Select(l => (l.Seq, l.SalesInvoiceId, l.ClsAmt)).Should().Equal((1, a, 40m), (2, b, 50m));
        second.ClsArNo.Should().NotBe(first.ClsArNo);
        (await InvoiceStateAsync(a)).Should().Be((0m, SalesInvoiceStatus.Closed));
        (await InvoiceStateAsync(b)).Should().Be((0m, SalesInvoiceStatus.Closed));
        (await Service.SearchAsync(new(first.ClsArNo[..6], customer, Day, Day), None)).Select(p => p.Id).Should().Contain([first.Id, second.Id]);
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T01"), Trait("Id", "SD-UT-712")]
    public async Task PartOfTheBalance_LeavesTheInvoicePartlyPaid()
    {
        var customer = await CustomerAsync();
        var invoice = await InvoiceAsync(customer, 100m);

        await Service.CreateAsync(Request(customer, 30m, Line(invoice, 30m, 2m)), "kim", None);

        (await InvoiceStateAsync(invoice)).Should().Be((68m, SalesInvoiceStatus.PartlyPaid));
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T02"), Trait("Id", "SD-UT-703")]
    public async Task AnInvoiceOfAnotherCustomer_VoidOrACreditMemo_IsRefused()
    {
        var customer = await CustomerAsync();
        var other = await InvoiceAsync(await CustomerAsync(), 100m);
        var voided = await InvoiceAsync(customer, 100m, status: SalesInvoiceStatus.Void);
        var memo = await InvoiceAsync(customer, 100m, type: SalesInvoiceTypes.CreditMemo);

        foreach (var invoice in new[] { other, voided, memo })
        {
            (await RefusedAsync(Request(customer, 10m, Line(invoice, 10m)))).Should().Be(ArReceiptRules.InvoiceCode);
        }
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T03"), Trait("Id", "SD-UT-704")]
    public async Task ANegativeAmountOrDiscount_OrBoth0_IsRefused()
    {
        var customer = await CustomerAsync();
        var invoice = await InvoiceAsync(customer, 100m);

        (await RefusedAsync(Request(customer, 10m, Line(invoice, -10m)))).Should().Be(ArReceiptRules.AmountCode);
        (await RefusedAsync(Request(customer, 10m, Line(invoice, 10m, -1m)))).Should().Be(ArReceiptRules.AmountCode);
        (await RefusedAsync(Request(customer, 10m, Line(invoice, 0m)))).Should().Be(ArReceiptRules.AmountCode);
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T04"), Trait("Id", "SD-UT-705")]
    public async Task AnAmountAboveTheBalance_SavesNothing()
    {
        var customer = await CustomerAsync();
        var a = await InvoiceAsync(customer, 100m);
        var b = await InvoiceAsync(customer, 50m);

        (await RefusedAsync(Request(customer, 200m, Line(a, 100m), Line(b, 50m, 0.01m)))).Should().Be(ArReceiptRules.BalanceCode);

        (await InvoiceStateAsync(a)).Should().Be((100m, SalesInvoiceStatus.Open));
        (await CountAsync("SELECT count(*) FROM sd_ar_receipt WHERE customer_id = @Id", customer)).Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T05"), Trait("Id", "SD-UT-706")]
    public async Task ASavedLine_CannotBeChanged()
    {
        var customer = await CustomerAsync();
        var invoice = await InvoiceAsync(customer, 100m);
        var receipt = await Service.CreateAsync(Request(customer, 100m, Line(invoice, 40m)), "kim", None);

        var change = () => Service.UpdateAsync(
            receipt.Id, Request(customer, 100m, new SaveArReceiptLineRequest(receipt.Lines[0].Id, invoice, 50m, 0m)) with
            {
                UpdatedAt = receipt.UpdatedAt,
            },
            "kim", None);

        (await change.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(ArReceiptRules.SavedLineCode);
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T06"), Trait("Id", "SD-UT-709"), Trait("Id", "SD-UT-713")]
    public async Task DeletingALineOrTheReceipt_GivesTheBalanceBack()
    {
        var customer = await CustomerAsync();
        var a = await InvoiceAsync(customer, 100m);
        var b = await InvoiceAsync(customer, 50m);
        var c = await InvoiceAsync(customer, 20m);
        var receipt = await Service.CreateAsync(Request(customer, 150m, Line(a, 98m, 2m), Line(b, 50m)), "kim", None);

        var changed = await Service.UpdateAsync(
            receipt.Id, Request(customer, 150m, Keep(receipt.Lines[0]), Line(c, 20m)) with { UpdatedAt = receipt.UpdatedAt }, "kim", None);

        changed.Lines.Select(l => (l.Seq, l.SalesInvoiceId)).Should().Equal((1, a), (3, c));
        (await InvoiceStateAsync(b)).Should().Be((50m, SalesInvoiceStatus.Open));
        (await InvoiceStateAsync(c)).Should().Be((0m, SalesInvoiceStatus.Closed));

        await Service.DeleteAsync(receipt.Id, changed.UpdatedAt, "kim", None);

        (await InvoiceStateAsync(a)).Should().Be((100m, SalesInvoiceStatus.Open));
        (await InvoiceStateAsync(c)).Should().Be((20m, SalesInvoiceStatus.Open));
        (await CountAsync("SELECT count(*) FROM sd_ar_clear WHERE ar_receipt_id = @Id", receipt.Id)).Should().Be(0);
        var read = () => Service.GetAsync(receipt.Id, None);
        await read.Should().ThrowAsync<NotFoundException>();
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T07"), Trait("Id", "SD-UT-707")]
    public async Task TheTotals_AreTheLineSums_NotRequestValues()
    {
        var customer = await CustomerAsync();
        var a = await InvoiceAsync(customer, 100m);
        var b = await InvoiceAsync(customer, 50m);

        var receipt = await Service.CreateAsync(Request(customer, 100.004m, Line(a, 60m, 1m), Line(b, 25.555m, 0.5m)), "kim", None);

        // BC-BR-421: amounts in the currency's decimals
        (receipt.ReceiveAmt, receipt.TotalAmt, receipt.DcAmt, receipt.UnappliedAmt).Should().Be((100m, 85.56m, 1.5m, 14.44m));
        (await CountAsync("SELECT count(*) FROM sd_ar_receipt WHERE id = @Id AND total_amt = 85.56 AND dc_amt = 1.5", receipt.Id))
            .Should().Be(1);
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T08"), Trait("Id", "SD-UC-029-T13"), Trait("Id", "SD-UT-708")]
    public async Task TheUnappliedAmount_IsReceivedLessTotal_AndATotalAboveTheReceivedAmountIsRefused()
    {
        var customer = await CustomerAsync();
        var a = await InvoiceAsync(customer, 1000m);
        var b = await InvoiceAsync(customer, 1000m);

        var receipt = await Service.CreateAsync(Request(customer, 1000m, Line(a, 600m), Line(b, 300m)), "kim", None);
        receipt.UnappliedAmt.Should().Be(100m);

        var over = () => Service.UpdateAsync(
            receipt.Id, Request(customer, 1000m, Line(a, 700m), Line(b, 400m)) with { UpdatedAt = receipt.UpdatedAt }, "kim", None);
        var lower = () => Service.UpdateAsync(
            receipt.Id, Request(customer, 899m, Keep(receipt.Lines[0]), Keep(receipt.Lines[1])) with { UpdatedAt = receipt.UpdatedAt }, "kim",
            None);

        (await over.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(ArReceiptRules.ReceiveAmtCode);
        (await lower.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(ArReceiptRules.ReceiveAmtCode);
        (await InvoiceStateAsync(a)).Should().Be((400m, SalesInvoiceStatus.PartlyPaid));
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T09"), Trait("Id", "SD-UT-714")]
    public async Task TheCustomerOfASavedReceipt_CannotChange()
    {
        var customer = await CustomerAsync();
        var other = await CustomerAsync();
        var receipt = await Service.CreateAsync(Request(customer, 10m), "kim", None);

        var change = () => Service.UpdateAsync(receipt.Id, Request(other, 10m) with { UpdatedAt = receipt.UpdatedAt }, "kim", None);

        (await change.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(ArReceiptRules.CustomerLockedCode);
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T10"), Trait("Id", "SD-UT-710")]
    public async Task ANewReceiptDate_MovesTheLineDates()
    {
        var customer = await CustomerAsync();
        var invoice = await InvoiceAsync(customer, 100m);
        var receipt = await Service.CreateAsync(Request(customer, 40m, Line(invoice, 40m)), "kim", None);

        var moved = await Service.UpdateAsync(
            receipt.Id, Request(customer, 40m, Keep(receipt.Lines[0])) with { ClsDt = Day.AddDays(3), UpdatedAt = receipt.UpdatedAt }, "kim",
            None);

        moved.ClsDt.Should().Be(Day.AddDays(3));
        (await CountAsync("SELECT count(*) FROM sd_ar_clear WHERE ar_receipt_id = @Id AND cls_dt = '2026-12-07'", receipt.Id)).Should().Be(1);
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T11"), Trait("Id", "SD-UT-712"), Trait("Rule", "SD-BR-104")]
    public async Task AnInvoiceWithReceiptLines_IsLocked_UntilTheLinesAreDeleted()
    {
        var customer = await CustomerAsync();
        var invoice = await InvoiceAsync(customer, 100m);
        var receipt = await Service.CreateAsync(Request(customer, 40m, Line(invoice, 40m)), "kim", None);

        var (balance, _) = await InvoiceStateAsync(invoice);
        var locked = () => SalesInvoiceRules.EnsureOpen("IV", 100m, balance);
        locked.Should().Throw<DomainException>().Which.Code.Should().Be(SalesInvoiceRules.PaidCode);

        await Service.UpdateAsync(receipt.Id, Request(customer, 40m) with { UpdatedAt = receipt.UpdatedAt }, "kim", None);

        var (open, status) = await InvoiceStateAsync(invoice);
        (open, status).Should().Be((100m, SalesInvoiceStatus.Open));
        SalesInvoiceRules.EnsureOpen("IV", 100m, open);
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T12"), Trait("Id", "SD-UT-705"), Trait("Id", "SD-UT-713")]
    public async Task TwoReceiptsAtOnce_DoNotReceiveMoreThanTheBalance()
    {
        var customer = await CustomerAsync();
        var invoice = await InvoiceAsync(customer, 100m);

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            try
            {
                await Service.CreateAsync(Request(customer, 60m, Line(invoice, 60m)), "kim", None);
                return null;
            }
            catch (DomainException e)
            {
                return e.Code;
            }
        }));

        results.Should().BeEquivalentTo([null, ArReceiptRules.BalanceCode]);
        (await InvoiceStateAsync(invoice)).Should().Be((40m, SalesInvoiceStatus.PartlyPaid));
    }

    [DatabaseFact, Trait("Id", "SD-UC-029-T14"), Trait("Id", "SD-UT-722"), Trait("Rule", "BC-BR-414")]
    public async Task AKrCompany_ReceivesAUsdInvoiceAtAnotherRate_AndKeepsTheExchangeDifferenceInKrw()
    {
        var kr = await KrCompanyAsync();
        var customer = await CustomerAsync(kr);
        var invoice = await InvoiceAsync(customer, 1000m, rate: 1382.5m, company: kr);
        var service = For(new FixedCompany(kr));

        var receipt = await service.CreateAsync(
            Request(customer, 1000m, Line(invoice, 1000m)) with { CurrencyCode = "USD", ExchangeRate = 1400m }, "kim", None);

        (receipt.CurrencyCode, receipt.ExchangeRate, receipt.UnappliedAmt).Should().Be(("USD", 1400m, 0m));
        receipt.Lines.Single().FxDiffBaseAmt.Should().Be(17500m);
        (await InvoiceStateAsync(invoice)).Should().Be((0m, SalesInvoiceStatus.Closed));
        (await CountAsync("SELECT count(*) FROM sd_ar_receipt WHERE id = @Id AND company_id = " + kr, receipt.Id)).Should().Be(1);
    }

    [DatabaseFact, Trait("Id", "SD-UT-711"), Trait("Id", "SD-UT-721"), Trait("Rule", "SD-BR-260")]
    public async Task OpenInvoices_AreTheCustomersInvoicesWithABalance_ByInvoiceDate_WithTheirCredit()
    {
        var customer = await CustomerAsync();
        var late = await InvoiceAsync(customer, 100m, day: Day.AddDays(2));
        var early = await InvoiceAsync(customer, 50m, day: Day.AddDays(-5));
        await InvoiceAsync(customer, 70m, status: SalesInvoiceStatus.Void);
        await InvoiceAsync(customer, 30m, type: SalesInvoiceTypes.CreditMemo);
        await InvoiceAsync(customer, 10m, currency: "EUR");
        var receipt = await Service.CreateAsync(Request(customer, 20m, Line(early, 20m)), "kim", None);
        var credited = await CreditAsync(late, 15m);

        var open = await Service.OpenInvoicesAsync(customer, "usd", null, None);
        var forReceipt = await Service.OpenInvoicesAsync(customer, "USD", receipt.Id, None);
        var read = await Service.GetAsync(receipt.Id, None);

        open.Select(i => (i.SalesInvoiceId, i.BalAmt, i.CreditAmt)).Should().Equal((early, 30m, 0m), (late, 100m, credited));
        forReceipt.Select(i => i.SalesInvoiceId).Should().Equal(late);
        (await Service.OpenInvoicesAsync(customer, null, null, None)).Should().HaveCount(3);
        read.Lines.Single().Should().Match<ArReceiptLineDto>(l => l.BalAmt == 30m && l.TotDnAmt == 50m && l.CreditAmt == 0m);
    }

    [DatabaseFact, Trait("Id", "SD-UT-702")]
    public async Task APaymentMethodNotInUse_IsRefused()
    {
        var customer = await CustomerAsync();

        (await RefusedAsync(Request(customer, 10m) with { PayMethod = "BARTER" })).Should().Be(ArReceiptRules.RequiredCode);
        (await Service.CreateAsync(Request(customer, 10m) with { PayMethod = "wire_transfer" }, "kim", None)).PayMethod
            .Should().Be("WIRE_TRANSFER");
    }

    [DatabaseFact, Trait("Id", "SD-UT-721")]
    public async Task TheCurrencyOfAReceiptWithLines_CannotChange()
    {
        var customer = await CustomerAsync();
        var invoice = await InvoiceAsync(customer, 100m);
        var receipt = await Service.CreateAsync(Request(customer, 40m, Line(invoice, 40m)), "kim", None);

        var change = () => Service.UpdateAsync(
            receipt.Id,
            Request(customer, 40m, Keep(receipt.Lines[0])) with { CurrencyCode = "EUR", ExchangeRate = 1.1m, UpdatedAt = receipt.UpdatedAt },
            "kim", None);

        (await change.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(ArReceiptRules.CurrencyMismatchCode);
    }

    [DatabaseFact]
    public async Task StaleUpdatedAt_Is409()
    {
        var customer = await CustomerAsync();
        var receipt = await Service.CreateAsync(Request(customer, 10m), "kim", None);
        await Service.UpdateAsync(receipt.Id, Request(customer, 10m) with { Remarks = "x", UpdatedAt = receipt.UpdatedAt }, "kim", None);

        var update = () => Service.UpdateAsync(receipt.Id, Request(customer, 10m) with { UpdatedAt = receipt.UpdatedAt }, "kim", None);
        var delete = () => Service.DeleteAsync(receipt.Id, receipt.UpdatedAt, "kim", None);

        await update.Should().ThrowAsync<ConcurrencyException>();
        await delete.Should().ThrowAsync<ConcurrencyException>();
    }

    private ArReceiptService For(ICompanyContext company) => new(
        db.Get<IArReceiptRepository>(), db.Get<ICodeRepository>(), db.Get<ILocalizationRepository>(), db.Get<IExchangeRateRepository>(),
        db.Get<IBusinessPlaceRepository>(), new DocumentNumberService(db.Get<IDocumentNumberRepository>(), company),
        db.Get<IUnitOfWorkFactory>(), company, db.Publisher(company));

    private static SaveArReceiptRequest Request(long customer, decimal receiveAmt, params SaveArReceiptLineRequest[] lines) =>
        new(customer, Day, "CHECK", null, null, null, receiveAmt, null, lines, null);

    private static SaveArReceiptLineRequest Line(long invoice, decimal amount, decimal discount = 0m) => new(null, invoice, amount, discount);

    private static SaveArReceiptLineRequest Keep(ArReceiptLineDto line) => new(line.Id, line.SalesInvoiceId, line.ClsAmt, line.DcAmt);

    private async Task<string?> RefusedAsync(SaveArReceiptRequest request)
    {
        var create = () => Service.CreateAsync(request, "kim", None);
        return (await create.Should().ThrowAsync<DomainException>()).Which.Code;
    }

    // A USD customer of the fixture company, or of the given company
    private async Task<long> CustomerAsync(long? company = null)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.ExecuteScalarAsync<long>(
            """
            INSERT INTO bc_customer (company_id, c_name, currency_code, created_by, updated_by)
            VALUES (@Company, 'Customer ' || @Key, 'USD', 't', 't') RETURNING id
            """,
            new { Company = company ?? db.Company.CompanyId, Key = Guid.NewGuid().ToString("N")[..8] });
    }

    // A sales invoice (or Credit Memo) with nothing received, on the company's default warehouse and business place
    private async Task<long> InvoiceAsync(
        long customer, decimal total, string type = SalesInvoiceTypes.Invoice, string status = SalesInvoiceStatus.Open, string currency = "USD",
        decimal rate = 1m, DateOnly? day = null, long? company = null)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.ExecuteScalarAsync<long>(
            """
            INSERT INTO sd_sales_invoice (company_id, dn_no, type, status, customer_id, dn_dt, due_dt, warehouse_id, currency_code,
                                          exchange_rate, business_place_id, supply_amt, tot_dn_amt, tot_base_amt, bal_amt, created_by, updated_by)
            SELECT @Company, 'IV' || @Key, @Type, @Status, @Customer, @Day, @Day, w.id, @Currency, @Rate, p.id, @Total, @Total,
                   @Total * @Rate, @Total, 't', 't'
            FROM bc_warehouse w, bc_business_place p
            WHERE w.company_id = @Fixture AND w.is_default AND p.company_id = @Company AND p.is_default
            RETURNING id
            """,
            new
            {
                Company = company ?? db.Company.CompanyId,
                Fixture = db.Company.CompanyId,
                Key = Guid.NewGuid().ToString("N")[..10],
                Type = type,
                Status = status,
                Customer = customer,
                Day = day ?? Day,
                Currency = currency,
                Rate = rate,
                Total = total,
            });
    }

    // A Credit Memo of the customer applied to the invoice from the invoice screen (sd_cm_apply 'I'); returns the applied amount
    private async Task<decimal> CreditAsync(long invoice, decimal amount)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var customer = await connection.ExecuteScalarAsync<long>("SELECT customer_id FROM sd_sales_invoice WHERE id = @Id", new { Id = invoice });
        var memo = await InvoiceAsync(customer, amount, type: SalesInvoiceTypes.CreditMemo);
        await connection.ExecuteAsync(
            """
            WITH a AS (INSERT INTO sd_cm_apply (company_id, sales_invoice_id, total_amt, cls_dt, apply_flag, created_by, updated_by)
                       VALUES (@Company, @Invoice, @Amount, @Day, 'I', 't', 't') RETURNING id)
            INSERT INTO sd_cm_clear (company_id, cm_apply_id, credit_memo_id, cls_dt, cls_amt, credit_amt, created_by, updated_by)
            SELECT @Company, a.id, @Memo, @Day, @Amount, @Amount, 't', 't' FROM a
            """,
            new { Company = db.Company.CompanyId, Invoice = invoice, Memo = memo, Amount = amount, Day });
        return amount;
    }

    // A KR company (base currency KRW) with a default business place and the CHECK payment method
    private async Task<long> KrCompanyAsync()
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.ExecuteScalarAsync<long>(
            """
            WITH c AS (INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone,
                                               tax_calc_mode, created_by, updated_by)
                       VALUES ('KR' || @Key, 'Receipt KR ' || @Key, 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id),
                 p AS (INSERT INTO bc_business_place (company_id, business_place_code, business_place_name, is_default, created_by, updated_by)
                       SELECT c.id, 'MAIN', 'Main', true, 't', 't' FROM c),
                 m AS (INSERT INTO sys_code_major (company_id, major_code, created_by, updated_by)
                       SELECT c.id, 'AR_PAYMENT_METHOD', 't', 't' FROM c RETURNING id, company_id),
                 n AS (INSERT INTO sys_code_minor (company_id, major_id, minor_code, sort_order, created_by, updated_by)
                       SELECT m.company_id, m.id, 'CHECK', 40, 't', 't' FROM m)
            SELECT id FROM c
            """,
            new { Key = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant() });
    }

    private async Task<(decimal BalAmt, string Status)> InvoiceStateAsync(long id)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.QuerySingleAsync<(decimal, string)>("SELECT bal_amt, status FROM sd_sales_invoice WHERE id = @Id", new { Id = id });
    }

    private async Task<int> CountAsync(string sql, long id)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.ExecuteScalarAsync<int>(sql, new { Id = id });
    }

    private sealed class FixedCompany(long companyId) : ICompanyContext
    {
        public long CompanyId { get; } = companyId;
    }

    [GeneratedRegex(@"^CR2612\d{6}$")]
    private static partial Regex Number();
}
