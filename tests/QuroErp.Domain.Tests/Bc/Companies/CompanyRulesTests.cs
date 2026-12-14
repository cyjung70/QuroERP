using FluentAssertions;
using QuroErp.Domain.Bc.Companies;
using QuroErp.Domain.Bc.Taxes;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Tests.Bc.Companies;

/// <summary>Company rules (BC-BR-302, 303, 313, 315, 316, 318) and the KR business number (BC-BR-521).</summary>
public class CompanyRulesTests
{
    private static readonly CompanyFields Us = new(
        "Quro", null, null, null, null, null, null, null, "US", "USD", "en", "America/New_York", null);

    [Theory, Trait("Id", "BC-UT-301"), Trait("Rule", "BC-BR-301")]
    [InlineData(" krco ", "KRCO")]
    [InlineData("US-01_A", "US-01_A")]
    [InlineData("ABCDEFGHIJ", "ABCDEFGHIJ")]
    public void NormalizeCode_TrimsAndUpperCases(string code, string expected) =>
        CompanyRules.NormalizeCode(code).Should().Be(expected);

    [Theory, Trait("Id", "BC-UT-301"), Trait("Rule", "BC-BR-301")]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("ABCDEFGHIJK")]
    [InlineData("BAD CODE")]
    [InlineData("KR.CO")]
    [InlineData("회사")]
    public void NormalizeCode_MissingTooLongOrOtherCharacters_IsBcE301(string? code)
    {
        var act = () => CompanyRules.NormalizeCode(code);

        act.Should().Throw<DomainException>().Which.Should().BeEquivalentTo(new { Code = "BC-E-301", Args = new object[] { "CompanyCode" } });
    }

    [Fact, Trait("Id", "BC-UT-302")]
    public void Text_IsTrimmed_CodesAreCased_AndDefaultBillingFlowIsShipAndBill()
    {
        var fields = CompanyRules.Normalize(Us with { Name = " Quro Inc ", Email = " a@b.co ", Contact = " ", CountryCode = "us", DefaultLangCode = "EN" });

        fields.Should().Be(Us with { Name = "Quro Inc", Email = "a@b.co", DefaultBillingFlow = "SHIP_AND_BILL" });
    }

    [Theory, Trait("Id", "BC-UT-302")]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("12345678901234567890123456789012345678901")]
    public void MissingOrLongName_IsBcE302(string? name)
    {
        var act = () => CompanyRules.Normalize(Us with { Name = name });

        var error = act.Should().Throw<DomainException>().Which;
        error.Code.Should().Be(CompanyRules.InvalidNameCode);
        error.Args.Should().Equal("Name");
    }

    [Theory, Trait("Id", "BC-UT-303")]
    [InlineData("Billto", 201)]
    [InlineData("Shipto", 201)]
    [InlineData("Contact", 41)]
    [InlineData("TelNo", 21)]
    [InlineData("FaxNo", 21)]
    [InlineData("Represent", 31)]
    public void LongText_IsBcE303WithTheField(string field, int length)
    {
        var value = new string('x', length);
        var fields = field switch
        {
            "Billto" => Us with { Billto = value },
            "Shipto" => Us with { Shipto = value },
            "Contact" => Us with { Contact = value },
            "TelNo" => Us with { TelNo = value },
            "FaxNo" => Us with { FaxNo = value },
            _ => Us with { Represent = value },
        };

        var act = () => CompanyRules.Normalize(fields);

        var error = act.Should().Throw<DomainException>().Which;
        error.Code.Should().Be(CompanyRules.InvalidFieldCode);
        error.Args.Should().Equal(field);
    }

    [Fact, Trait("Id", "BC-UT-303")]
    public void TextAtTheLimits_IsAllowed() =>
        CompanyRules.Normalize(Us with { Billto = new string('x', 200), TelNo = new string('1', 20), Email = "abcdefghij@abcdefghijklmn.com" });

    [Theory, Trait("Id", "BC-UT-303")]
    [InlineData("not-an-email")]
    [InlineData("a@b")]
    [InlineData("abcdefghijkl@abcdefghijklmn.com")]
    public void BadOrLongEmail_IsBcE303(string email)
    {
        var act = () => CompanyRules.Normalize(Us with { Email = email });

        act.Should().Throw<DomainException>().Which.Args.Should().Equal("Email");
    }

    [Fact, Trait("Id", "BC-UT-313")]
    public void MvpCountries_AreUsAndKr() => CompanyRules.Countries.Should().BeEquivalentTo(["US", "KR"]);

    // BC-BR-315: the registration number is the business place's, so a KR company saves without one
    [Fact, Trait("Id", "BC-UT-315"), Trait("Rule", "BC-BR-315")]
    public void KrCompany_NeedsNoRegisterNo() =>
        CompanyRules.Normalize(Us with { CountryCode = "KR" }).CountryCode.Should().Be("KR");

    [Theory, Trait("Id", "BC-UT-521")]
    [InlineData("2208162517", "2208162517")]
    [InlineData("123-45-67891", "1234567891")]
    [InlineData("1048145376", null)]
    [InlineData("", null)]
    public void KrBusinessNumber_ChecksTheCheckDigit(string input, string? expected) => KrBusinessNumber.Normalize(input).Should().Be(expected);

    [Theory, Trait("Id", "BC-UT-316"), Trait("Rule", "BC-BR-316")]
    [InlineData("ship_and_bill", "SHIP_AND_BILL")]
    [InlineData(" SHIP_THEN_BILL ", "SHIP_THEN_BILL")]
    [InlineData("Bill_Then_Ship", "BILL_THEN_SHIP")]
    [InlineData(null, "SHIP_AND_BILL")]
    public void DefaultBillingFlow_TakesTheThreeValues_InUpperCase(string? input, string expected) =>
        CompanyRules.Normalize(Us with { DefaultBillingFlow = input }).DefaultBillingFlow.Should().Be(expected);

    [Fact, Trait("Id", "BC-UT-316")]
    public void TheThreeBillingFlows_AreInScreenOrder() =>
        CompanyRules.BillingFlows.Should().Equal("SHIP_AND_BILL", "SHIP_THEN_BILL", "BILL_THEN_SHIP");

    [Theory, Trait("Id", "BC-UT-316"), Trait("Rule", "BC-BR-316")]
    [InlineData("MONTHLY")]
    [InlineData("WITH_SHIPMENT")]
    [InlineData("SEPARATE")]
    public void AnotherValue_IsBcE316(string value)
    {
        var act = () => CompanyRules.Normalize(Us with { DefaultBillingFlow = value });

        var error = act.Should().Throw<DomainException>().Which;
        error.Code.Should().Be(CompanyRules.BillingFlowCode);
        error.Args.Should().Equal(value);
    }

    [Theory, Trait("Id", "BC-UT-318"), Trait("Rule", "BC-BR-318")]
    [InlineData("America/New_York", true)]
    [InlineData("Asia/Seoul", true)]
    [InlineData("Mars/Olympus", false)]
    [InlineData("Korea Standard Time", false)]
    [InlineData(" ", false)]
    [InlineData(null, false)]
    public void TimeZone_MustBeAKnownIanaName(string? timeZone, bool known) =>
        CompanyRules.IsKnownTimeZone(timeZone).Should().Be(known);

    [Fact, Trait("Id", "BC-UT-318"), Trait("Rule", "BC-BR-318")]
    public void Normalize_TrimsTheTimeZone() =>
        CompanyRules.Normalize(Us with { TimeZone = " Asia/Seoul " }).TimeZone.Should().Be("Asia/Seoul");
}
