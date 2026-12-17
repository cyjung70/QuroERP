using FluentAssertions;
using QuroErp.Validation.DocumentRules;

namespace QuroErp.Validation.Tests.DocumentRules;

/// <summary>BC-BR-545: a save request never carries the tax amount; the server calculates it from the tax code and amounts.</summary>
public class TaxAmountNotEnteredTests
{
    private sealed record Header(decimal? TaxAmt);

    private sealed record Line(long ItemId, decimal? TaxAmt);

    public static TheoryData<string> Sets => ["salesOrder", "shipment", "goodsReceipt", "supplierInvoice", "quotation", "salesInvoice", "creditMemo", "purchaseOrder"];

    private static readonly DocumentRuleSet[] All =
    [
        SalesOrderRules.Set, ShipmentRules.Set, GoodsReceiptRules.Set, SupplierInvoiceRules.Set,
        QuotationRules.Set, SalesInvoiceRules.Set, CreditMemoRules.Set, PurchaseOrderRules.Set,
    ];

    [Theory, Trait("Id", "BC-UT-545"), Trait("Rule", "BC-BR-545")]
    [MemberData(nameof(Sets))]
    public void EveryTaxDocument_RefusesAHeaderAndALineTaxAmount_EvenZero(string name)
    {
        var set = All.Single(s => s.Name == name);

        var result = set.Validate(
            FieldValues.Of(new Header(0m)), [FieldValues.Of(new Line(1, null)), FieldValues.Of(new Line(1, 1.00m))], FieldChecks.Entered);

        result.Errors.Should().Equal(
            new ValidationError(0, "taxAmt", DocumentRuleSet.TaxAmountEnteredCode),
            new ValidationError(2, "taxAmt", DocumentRuleSet.TaxAmountEnteredCode));
        result.Errors.Select(e => e.Value).Should().Equal("0", "1.00");
    }

    [Fact, Trait("Id", "BC-UT-545"), Trait("Rule", "BC-BR-545")]
    public void WithoutATaxAmount_TheRequestIsValid()
    {
        SalesInvoiceRules.Set.Validate(FieldValues.Of(new Header(null)), [FieldValues.Of(new Line(1, null))], FieldChecks.Entered)
            .IsValid.Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-545"), Trait("Rule", "BC-BR-545")]
    public void TheDomainAndTheScreenRuns_DoNotCheckIt_BecauseTheirValuesHoldTheCalculatedAmount()
    {
        var header = FieldValues.Of(new Header(12.5m));
        var lines = new[] { FieldValues.Of(new Line(1, 2.5m)) };

        SalesOrderRules.Set.Validate(header, lines).IsValid.Should().BeTrue();
        SalesOrderRules.Set.Validate(header, lines, FieldChecks.All).IsValid.Should().BeTrue();
    }
}
