using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;

namespace QuroErp.Domain.Tests.Bc.Tax;

public class TaxIncludedRulesTests
{
    [Theory, Trait("Id", "BC-UT-549"), Trait("Rule", "BC-BR-549")]
    [InlineData(CountryProfiles.Kr, true, true)]
    [InlineData(CountryProfiles.Kr, false, true)]
    [InlineData(CountryProfiles.Us, false, true)]
    [InlineData(CountryProfiles.Us, true, false)]
    public void Allowed_OnlyKrCompaniesMayBeVatIncluded(string country, bool taxIncluded, bool expected) =>
        TaxIncludedRules.Allowed(country, taxIncluded).Should().Be(expected);

    [Theory, Trait("Id", "BC-UT-550"), Trait("Rule", "BC-BR-550")]
    [InlineData(new[] { true }, false, false, true)]
    [InlineData(new[] { false }, true, true, false)]
    [InlineData(new[] { true, true }, false, false, true)]
    [InlineData(new[] { true, false }, true, false, false)]
    [InlineData(new[] { true, false }, false, true, true)]
    public void Default_TheEarlierDocumentWins_DifferentEarlierValuesGiveTheCompanyDefault(
        bool[] earlier, bool partner, bool companyDefault, bool expected) =>
        TaxIncludedRules.Default(CountryProfiles.Kr, earlier, partner, companyDefault).Should().Be(expected);

    [Theory, Trait("Id", "BC-UT-550"), Trait("Rule", "BC-BR-550")]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    public void Default_WithoutAnEarlierDocument_ThePartnerWins_ThenTheCompany(bool? partner, bool companyDefault, bool expected) =>
        TaxIncludedRules.Default(CountryProfiles.Kr, [], partner, companyDefault).Should().Be(expected);

    [Fact, Trait("Id", "BC-UT-550"), Trait("Rule", "BC-BR-549")]
    public void Default_UsCompany_IsAlwaysFalse() =>
        TaxIncludedRules.Default(CountryProfiles.Us, [true], true, true).Should().BeFalse();

    [Theory, Trait("Id", "BC-UT-550"), Trait("Rule", "BC-BR-550")]
    [InlineData(true, false, false, true)]
    [InlineData(null, true, false, true)]
    [InlineData(null, null, true, true)]
    [InlineData(null, null, false, false)]
    public void Resolve_TheSentValue_ThenTheStoredValue_ThenTheDefault(bool? sent, bool? stored, bool defaultValue, bool expected) =>
        TaxIncludedRules.Resolve(sent, stored, () => defaultValue).Should().Be(expected);

    [Theory, Trait("Id", "BC-UT-551"), Trait("Rule", "BC-BR-551")]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, true, false)]
    public void ChangeLocked_OnlyWhenAClearedDocumentChangesItsFlag(bool stored, bool taxIncluded, bool cleared, bool expected) =>
        TaxIncludedRules.ChangeLocked(stored, taxIncluded, cleared).Should().Be(expected);

    [Theory, Trait("Id", "BC-UT-553"), Trait("Rule", "BC-BR-553")]
    [InlineData(true, null, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void DiffersFromOriginal_WhenAnotherValueIsSent(bool original, bool? sent, bool expected) =>
        TaxIncludedRules.DiffersFromOriginal(original, sent).Should().Be(expected);

    [Theory, Trait("Id", "BC-UT-552"), Trait("Rule", "BC-BR-552")]
    [InlineData("10000", "10", true, 0, "11000")]
    [InlineData("10000", "10", false, 0, "10000")]
    [InlineData("10000", "0", true, 0, "10000")]
    [InlineData("1234.5", "10", true, 2, "1357.95")]
    [InlineData("999", "10", true, 0, "1099")]
    public void DefaultPrice_ATaxedLineOfAVatIncludedDocument_IsPriceTimesOnePlusRate(
        string price, string rate, bool taxIncluded, int decimals, string expected) =>
        TaxIncludedRules.DefaultPrice(decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture),
                decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture), taxIncluded, decimals)
            .Should().Be(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));

    [Theory, Trait("Id", "BC-UT-556"), Trait("Rule", "BC-BR-556")]
    [InlineData(new[] { true }, false)]
    [InlineData(new[] { true, true }, false)]
    [InlineData(new[] { false, false }, false)]
    [InlineData(new[] { true, false }, true)]
    [InlineData(new bool[0], false)]
    public void Mixed_OriginalInvoicesOfOneReturnMustAgree(bool[] originals, bool expected) =>
        TaxIncludedRules.Mixed(originals).Should().Be(expected);
}
