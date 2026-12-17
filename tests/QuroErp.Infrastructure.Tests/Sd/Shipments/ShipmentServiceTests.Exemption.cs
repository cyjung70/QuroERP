using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Contracts.Common;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.Shipments;

/// <summary>
/// BC-BR-525 on a shipment: a direct line without a tax code takes the exempt code when the ship-to state has a valid exemption
/// certificate; with only expired ones it keeps the customer's code and the save returns BC-W-525 (arg: state) once. The
/// SHIP_AND_BILL invoice the shipment makes bills the same codes. The save is not stopped.
/// </summary>
public partial class ShipmentServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-525"), Trait("Rule", "BC-BR-525")]
    public async Task OnlyAnExpiredCertificate_TaxesADirectLineWithTheCustomersCode_AndWarnsOnceWithTheState()
    {
        await ModeAsync("ALLOW_IN_MONTH");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 10m);
        await AddExemptionAsync(m.Customer, "OLD-" + m.Key, "TX", ShipDt.AddDays(-1));

        var sh = await Service.CreateAsync(Request(m, Direct(m.Item, 1m), Direct(m.Item, 1m)), "kim", None);
        var resaved = await Service.UpdateAsync(sh.Id, Saved(sh, [.. sh.Lines.OrderBy(l => l.Seq).Select(Keep)]), "kim", None);
        var entered = await Service.CreateAsync(Request(m, Direct(m.Item, 1m, taxCode: m.Vat10)), "kim", None);

        sh.Lines.Select(l => l.TaxCodeId).Should().AllBeEquivalentTo(m.Vat10);
        (await InvoiceLinesAsync(sh.SalesInvoiceId!.Value)).Select(l => l.TaxAmt).Should().Equal(10m, 10m);
        sh.Warnings.Should().BeEquivalentTo([new ApiWarning("BC-W-525", ["TX"])], "one warning for the state, not one per line");
        (await CertificateNoAsync(sh.SalesInvoiceId!.Value)).Should().BeNull("an expired certificate does not exempt");
        resaved.Warnings.Should().BeEmpty("no new line took the default");
        entered.Warnings.Should().BeEmpty("the line's tax code was entered");
        (await Service.GetAsync(sh.Id, None)).Warnings.Should().BeEmpty("a warning belongs to the save");
    }

    [DatabaseFact, Trait("Id", "BC-UT-525"), Trait("Rule", "BC-BR-525")]
    public async Task AValidCertificate_ExemptsADirectLine_WithoutAWarning()
    {
        await ModeAsync("ALLOW_IN_MONTH");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 10m);
        var exempt = await TaxCodeOfKindAsync("SALES_TAX_EXEMPT");
        await AddExemptionAsync(m.Customer, "OLD-" + m.Key, "TX", ShipDt.AddDays(-1));
        await AddExemptionAsync(m.Customer, "NEW-" + m.Key, "TX", ShipDt);

        var sh = await Service.CreateAsync(Request(m, Direct(m.Item, 1m)), "kim", None);

        sh.Lines.Single().TaxCodeId.Should().Be(exempt);
        (await InvoiceLinesAsync(sh.SalesInvoiceId!.Value)).Select(l => l.TaxAmt).Should().Equal(0m);
        sh.Warnings.Should().BeEmpty();
        (await CertificateNoAsync(sh.SalesInvoiceId!.Value)).Should().Be("NEW-" + m.Key, "SD-BR-133: the invoice keeps the certificate");

        // A later save that adds no exempted line keeps the invoice's certificate number
        var resaved = await Service.UpdateAsync(sh.Id, Saved(sh, [.. sh.Lines.Select(Keep)]), "kim", None);
        (await CertificateNoAsync(resaved.SalesInvoiceId!.Value)).Should().Be("NEW-" + m.Key);
    }

    [DatabaseFact, Trait("Id", "BC-UT-525"), Trait("Rule", "BC-BR-525"), Trait("Rule", "SD-BR-133")]
    public async Task AnOrderLine_KeepsTheOrderLinesTaxCode_WhateverTheCertificates()
    {
        await ModeAsync("ALLOW_IN_MONTH");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 10m);
        var so = await OrderAsync(m, ShipAndBill, (m.Item, 5m, 100m, 0m, m.Vat10), (m.Item, 5m, 100m, 0m, m.Vat10));
        await AddExemptionAsync(m.Customer, "OLD-" + m.Key, "TX", ShipDt.AddDays(-1));

        var expired = await Service.CreateAsync(Request(m, OrderLine(so.Lines[0], m.Item, 1m)), "kim", None);
        await AddExemptionAsync(m.Customer, "NEW-" + m.Key, "TX", ShipDt);
        var valid = await Service.CreateAsync(Request(m, OrderLine(so.Lines[1], m.Item, 1m)), "kim", None);

        foreach (var sh in new[] { expired, valid })
        {
            sh.Lines.Single().TaxCodeId.Should().Be(m.Vat10, "an order line bills its order line's tax code");
            sh.Warnings.Should().BeEmpty("no line took the default");
            (await InvoiceLinesAsync(sh.SalesInvoiceId!.Value)).Select(l => l.TaxAmt).Should().Equal(10m);
            (await CertificateNoAsync(sh.SalesInvoiceId!.Value)).Should().BeNull("no line was exempted by the certificate");
        }
    }

    [DatabaseFact, Trait("Id", "BC-UT-525"), Trait("Rule", "BC-BR-525")]
    public async Task AKrShipment_DoesNotLookAtCertificates_AndDoesNotWarn()
    {
        await ModeAsync("ALLOW_IN_MONTH");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 10m);
        await AddExemptionAsync(m.Customer, "OLD-" + m.Key, "TX", ShipDt.AddDays(-1));
        await ExecuteAsync("UPDATE bc_company SET country_code = 'KR' WHERE id > @Id", 0);
        try
        {
            var sh = await Service.CreateAsync(Request(m, Direct(m.Item, 1m)), "kim", None);

            sh.Lines.Single().TaxCodeId.Should().Be(m.Vat10);
            sh.Warnings.Should().BeEmpty();
        }
        finally
        {
            await ExecuteAsync("UPDATE bc_company SET country_code = 'US' WHERE id > @Id", 0);
        }
    }

    private async Task<string?> CertificateNoAsync(long invoiceId) =>
        (await QueryAsync<string?>("SELECT tax_exemption_cert_no FROM sd_sales_invoice WHERE id = @Id", new { Id = invoiceId })).Single();

    private async Task AddExemptionAsync(long customer, string certificateNo, string state, DateOnly? validTo)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(
            """
            INSERT INTO sd_customer_tax_exemption (customer_id, certificate_no, state_code, valid_to, created_by, updated_by)
            VALUES (@Customer, @CertificateNo, @State, @ValidTo, 't', 't')
            """,
            new { Customer = customer, CertificateNo = certificateNo, State = state, ValidTo = validTo });
    }
}
