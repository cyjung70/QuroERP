using FluentAssertions;
using QuroErp.Validation.DocumentRules;

namespace QuroErp.Validation.Tests.DocumentRules;

/// <summary>Document rule sets (validation.md 2): data dictionary lengths and decimals, codes in one call, every error at once.</summary>
public class DocumentRuleSetTests
{
    private sealed record Header(string? Remarks, string? RefNo, decimal? ExchangeRate);

    private sealed record Line(long ItemId, string? ItemName, decimal SoQty, decimal SoPrc);

    [Fact, Trait("Id", "BC-UT-681")]
    public void Sets_TakeTheirDomainsFromTheDictionaryColumns()
    {
        SalesOrderRules.Set.HeaderRule("remarks")!.Domain!.Length.Should().Be(200);
        SalesOrderRules.Set.LineRule("soQty")!.ScaleCode.Should().Be(DocumentRuleSet.AppliedScaleCode);
        SalesOrderRules.Set.LineRule("itemId")!.CodeField.Should().Be(CodeFields.ItemId);
        SupplierInvoiceRules.Set.HeaderRule("exchangeRate")!.ScaleCode.Should().BeNull();
        ItemRules.Set.HeaderRule("memo2")!.Domain!.Length.Should().Be(50, "MM-BR-825 keeps the item memo at 50");
        WarehouseRules.Set.LineRule("warehouseName")!.Domain!.Length.Should().Be(100);
    }

    [Fact, Trait("Id", "BC-UT-682")]
    public void CheckField_RunsTheLengthAndDecimalRuleOfOneCell_WithoutCase()
    {
        GoodsReceiptRules.Set.CheckField(header: true, "RefNo", new string('r', 21))
            .Should().Be(new ValidationError(0, "refNo", ValidationCodes.MaxLength, [20]));
        GoodsReceiptRules.Set.CheckField(header: true, "refNo", new string('r', 20)).Should().BeNull();
        SalesOrderRules.Set.CheckField(header: false, "soQty", 1.234m)
            .Should().Be(new ValidationError(1, "soQty", DocumentRuleSet.AppliedScaleCode, ["soQty", 2]));
        SalesOrderRules.Set.CheckField(header: false, "itemCd", "NOPE").Should().BeNull("a field without a rule is not checked");
        SalesOrderRules.Set.CheckField(header: false, "itemId", "NOPE").Should().BeNull("codes need ValidateAsync");
    }

    [Fact, Trait("Id", "BC-UT-681"), Trait("Id", "BC-UT-683")]
    public async Task ValidateAsync_ReturnsEveryCellError_InRowOrder_AndAsksTheCodesOnce()
    {
        var codes = new FakeCodes(new HashSet<string> { "9" });
        var lines = new[] { new Line(9, "OK", 1.234m, 1.23456m), new Line(1, new string('n', 101), 1m, 1m), new Line(9, null, 1m, 1m) };

        var result = await SalesOrderRules.Set.ValidateAsync(
            FieldValues.Of(new Header(new string('r', 201), null, null)), [.. lines.Select(l => FieldValues.Of(l))], codes);

        result.Errors.Should().Equal(
            new ValidationError(0, "remarks", ValidationCodes.MaxLength, [200]),
            new ValidationError(1, "soQty", DocumentRuleSet.AppliedScaleCode, ["soQty", 2]),
            new ValidationError(1, "soPrc", DocumentRuleSet.AppliedScaleCode, ["soPrc", 4]),
            new ValidationError(1, "itemId", ValidationCodes.CodeNotFound),
            new ValidationError(2, "itemName", ValidationCodes.MaxLength, [100]),
            new ValidationError(3, "itemId", ValidationCodes.CodeNotFound));
        result.Errors.Select(e => e.Value).Should().Equal(new string('r', 201), "1.234", "1.23456", "9", new string('n', 101), "9");
        codes.Calls.Should().ContainSingle().Which.Field.Should().Be(CodeFields.ItemId);
        codes.Calls[0].Codes.Should().Equal("9", "1");
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void Validate_SkipsFieldsTheValuesDoNotHave_AndTrimsText()
    {
        var result = GoodsReceiptRules.Set.Validate(FieldValues.Of(new Header(null, " " + new string('9', 20) + " ", 1.5m)));

        result.IsValid.Should().BeTrue();
        GoodsReceiptRules.Set.Validate(FieldValues.Of(new Header(null, new string('9', 21), 1.12345678901m))).Errors.Should().Equal(
            new ValidationError(0, "refNo", ValidationCodes.MaxLength, [20]),
            new ValidationError(0, "exchangeRate", ValidationCodes.Scale, [10]));
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void FieldValues_ReadsSimplePropertiesByCamelCaseName_LaterSourcesWin()
    {
        var values = FieldValues.Of(new Line(3, "A", 1m, 2m), new Dictionary<string, object?> { ["itemName"] = "B" });

        values.Should().BeEquivalentTo(new Dictionary<string, object?> { ["itemId"] = 3L, ["itemName"] = "B", ["soQty"] = 1m, ["soPrc"] = 2m });
        FieldValues.FieldName("CName").Should().Be("cName");
        FieldValues.PropertyName("cName").Should().Be("CName");
    }

    private sealed class FakeCodes(IReadOnlySet<string> missing) : ICodeExistence
    {
        public List<(string Field, string[] Codes)> Calls { get; } = [];

        public Task<IReadOnlySet<string>> FindMissingAsync(string field, IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default)
        {
            Calls.Add((field, [.. codes]));
            return Task.FromResult<IReadOnlySet<string>>(codes.Where(missing.Contains).ToHashSet());
        }
    }
}
