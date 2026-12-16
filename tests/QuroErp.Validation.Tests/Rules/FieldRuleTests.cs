using FluentAssertions;
using QuroErp.Validation.Dictionary;
using QuroErp.Validation.Rules;

namespace QuroErp.Validation.Tests.Rules;

/// <summary>Field rules of BC-BR-681 and the error list of BC-BR-683.</summary>
public class FieldRuleTests
{
    private static readonly DataDictionary Dictionary = DataDictionary.Default;

    [Theory, Trait("Id", "BC-UT-681")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Required_MissingValue_AddsRequired(string? value)
    {
        var result = new ValidationResult();

        RequiredRule.Check(result, 0, "customerCode", value).Should().BeFalse();

        result.Errors.Should().Equal(new ValidationError(0, "customerCode", ValidationCodes.Required));
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void Required_ValuePresent_AddsNothing()
    {
        var result = new ValidationResult();

        RequiredRule.Check(result, 1, "quantity", 0m).Should().BeTrue();

        result.IsValid.Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void MaxLength_TextLongerThanDomain_AddsMaxLengthWithTheLength()
    {
        var result = new ValidationResult();

        MaxLengthRule.Check(result, Dictionary, 2, "itemCode", new string('A', 19)).Should().BeFalse();

        result.Errors.Should().Equal(new ValidationError(2, "itemCode", ValidationCodes.MaxLength, [18]));
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void MaxLength_TextAtTheLimit_AddsNothing()
    {
        var result = new ValidationResult();

        MaxLengthRule.Check(result, Dictionary, 2, "itemCode", new string('가', 18)).Should().BeTrue();
        MaxLengthRule.Check(result, Dictionary.GetDomain("Text100"), 0, "remark", null).Should().BeTrue();

        result.IsValid.Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void Scale_MorePlacesThanTheDomain_AddsScaleWithTheDomainMaximum()
    {
        var result = new ValidationResult();

        // The applied places (6) cannot raise the stored maximum of UnitPrice (4)
        ScaleRule.Check(result, Dictionary.GetDomain("UnitPrice"), 1, "unitPrice", 1.12345m, appliedScale: 6).Should().BeFalse();

        result.Errors.Should().Equal(new ValidationError(1, "unitPrice", ValidationCodes.Scale, [4]));
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void Scale_MorePlacesThanTheAppliedScale_AddsScaleWithTheAppliedPlaces()
    {
        var result = new ValidationResult();

        ScaleRule.Check(result, Dictionary.GetDomain("UnitPrice"), 1, "unitPrice", 1.123m, appliedScale: 2).Should().BeFalse();

        result.Errors.Should().Equal(new ValidationError(1, "unitPrice", ValidationCodes.Scale, [2]));
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void Scale_OverTheAppliedScaleWithAnAppliedCode_AddsThatCode()
    {
        var result = new ValidationResult();

        ScaleRule.Check(result, Dictionary.GetDomain("Quantity"), 3, "quantity", 1.5m, appliedScale: 0, appliedScaleCode: "BC-E-423")
            .Should().BeFalse();
        // Over the domain maximum the shared key stays, even with an applied code
        ScaleRule.Check(result, Dictionary.GetDomain("Quantity"), 4, "quantity", 1.555m, appliedScale: 2, appliedScaleCode: "BC-E-423")
            .Should().BeFalse();

        result.Errors.Should().Equal(
            new ValidationError(3, "quantity", "BC-E-423", [0]),
            new ValidationError(4, "quantity", ValidationCodes.Scale, [2]));
    }

    [Theory, Trait("Id", "BC-UT-681")]
    [InlineData("12.34")]
    [InlineData("12.3400")]
    [InlineData("-5")]
    public void Scale_WithinThePlaces_AddsNothing(string value)
    {
        var result = new ValidationResult();

        ScaleRule.Check(result, Dictionary.GetDomain("Amount"), 0, "amount", decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture))
            .Should().BeTrue();
        ScaleRule.Check(result, Dictionary.GetDomain("Amount"), 0, "amount", null).Should().BeTrue();

        result.IsValid.Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public async Task CodeExists_SeveralMissingCodes_ChecksThemInOneCallAndMarksEveryRow()
    {
        var codes = new FakeCodes("ITEM-1", "ITEM-2");
        var result = new ValidationResult();

        var valid = await CodeExistsRule.CheckAsync(result, codes, "itemCode",
            [(1, "ITEM-1"), (2, "NOPE-1"), (3, "NOPE-2"), (4, ""), (5, "NOPE-1"), (6, "ITEM-2")]);

        valid.Should().BeFalse();
        codes.Calls.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(["ITEM-1", "NOPE-1", "NOPE-2", "ITEM-2"]);
        result.Errors.Should().Equal(
            new ValidationError(2, "itemCode", ValidationCodes.CodeNotFound),
            new ValidationError(3, "itemCode", ValidationCodes.CodeNotFound),
            new ValidationError(5, "itemCode", ValidationCodes.CodeNotFound));
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public async Task CodeExists_NoCodes_DoesNotCall()
    {
        var codes = new FakeCodes();
        var result = new ValidationResult();

        (await CodeExistsRule.CheckAsync(result, codes, 0, "customerCode", null)).Should().BeTrue();

        codes.Calls.Should().BeEmpty();
        result.IsValid.Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void Compare_RelationBroken_AddsTheRuleCodeOnTheField()
    {
        var result = new ValidationResult();
        var orderDate = new DateOnly(2026, 12, 16);

        CompareRule.Check(result, 0, "dueDate", new DateOnly(2026, 12, 15), CompareOperator.GreaterThanOrEqual, "orderDate", orderDate, "SD-E-001")
            .Should().BeFalse();
        CompareRule.Check(result, 0, "dueDate", orderDate, CompareOperator.GreaterThanOrEqual, "orderDate", orderDate, "SD-E-001")
            .Should().BeTrue();
        CompareRule.Check<DateOnly>(result, 0, "dueDate", null, CompareOperator.GreaterThanOrEqual, "orderDate", orderDate, "SD-E-001")
            .Should().BeTrue();

        result.Errors.Should().Equal(new ValidationError(0, "dueDate", "SD-E-001", ["orderDate"]));
    }

    [Fact, Trait("Id", "BC-UT-683")]
    public async Task Rules_SeveralErrors_ReturnsThemAllWithoutStoppingAtTheFirst()
    {
        var result = new ValidationResult();

        RequiredRule.Check(result, 0, "customerCode", "");
        MaxLengthRule.Check(result, Dictionary, 1, "itemCode", new string('X', 30));
        ScaleRule.Check(result, Dictionary.GetDomain("Amount"), 1, "amount", 10.001m);
        await CodeExistsRule.CheckAsync(result, new FakeCodes(), "itemCode", [(2, "NOPE")]);
        CompareRule.Check(result, 2, "quantity", 5m, CompareOperator.LessThanOrEqual, "openQuantity", 3m, "SD-E-002");

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Equal(
            new ValidationError(0, "customerCode", ValidationCodes.Required),
            new ValidationError(1, "itemCode", ValidationCodes.MaxLength, [18]),
            new ValidationError(1, "amount", ValidationCodes.Scale, [2]),
            new ValidationError(2, "itemCode", ValidationCodes.CodeNotFound),
            new ValidationError(2, "quantity", "SD-E-002", ["openQuantity"]));
        result.HasError(1, "amount").Should().BeTrue();
        result.HasError(0, "amount").Should().BeFalse();
    }

    private sealed class FakeCodes(params string[] known) : ICodeExistence
    {
        public List<IReadOnlyCollection<string>> Calls { get; } = [];

        public Task<IReadOnlySet<string>> FindMissingAsync(string field, IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(codes);
            IReadOnlySet<string> missing = codes.Except(known).ToHashSet();
            return Task.FromResult(missing);
        }
    }
}
