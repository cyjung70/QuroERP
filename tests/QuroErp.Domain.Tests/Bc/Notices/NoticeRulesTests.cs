using FluentAssertions;
using QuroErp.Domain.Bc.Notices;
using QuroErp.Validation;

namespace QuroErp.Domain.Tests.Bc.Notices;

/// <summary>Notice board rules (notice-board.md 2, BC-BR-652~655).</summary>
public class NoticeRulesTests
{
    [Fact, Trait("Id", "BC-UT-652"), Trait("Rule", "BC-BR-652")]
    public void Normalize_TrimsTheTitle_AndKeepsTheBodyAsSent()
    {
        var (content, errors) = NoticeRules.Normalize("  Holiday  ", "  <b>closed</b> on Friday\n");

        errors.IsValid.Should().BeTrue();
        content.Should().Be(new NoticeContent("Holiday", "  <b>closed</b> on Friday\n"));
    }

    [Fact, Trait("Id", "BC-UT-652"), Trait("Rule", "BC-BR-652")]
    public void Normalize_TitleOf200AfterTrimming_IsValid()
    {
        var (content, errors) = NoticeRules.Normalize(" " + new string('가', 200) + " ", "b");

        errors.IsValid.Should().BeTrue();
        content!.Title.Should().HaveLength(200);
    }

    [Fact, Trait("Id", "BC-UT-652"), Trait("Rule", "BC-BR-652")]
    public void Normalize_TitleOver200_GivesMaxLength200()
    {
        var (content, errors) = NoticeRules.Normalize(new string('a', 201), "b");

        content.Should().BeNull();
        errors.Errors.Should().Equal(new ValidationError(0, "title", ValidationCodes.MaxLength, [200]));
    }

    [Theory, Trait("Id", "BC-UT-652"), Trait("Rule", "BC-BR-652")]
    [InlineData(null, null)]
    [InlineData("  ", "")]
    [InlineData("", " \n ")]
    public void Normalize_MissingTitleAndBody_GivesBothErrorsAtOnce(string? title, string? body)
    {
        var (content, errors) = NoticeRules.Normalize(title, body);

        content.Should().BeNull();
        errors.Errors.Should().Equal(
            new ValidationError(0, "title", ValidationCodes.Required), new ValidationError(0, "body", ValidationCodes.Required));
    }

    [Fact, Trait("Id", "BC-UT-655"), Trait("Rule", "BC-BR-655")]
    public void NormalizeComment_Of1000_IsValid_AndOver1000_GivesMaxLength1000()
    {
        NoticeRules.NormalizeComment(new string('x', 1000)).Errors.IsValid.Should().BeTrue();

        var (body, errors) = NoticeRules.NormalizeComment(new string('x', 1001));

        body.Should().BeNull();
        errors.Errors.Should().Equal(new ValidationError(0, "body", ValidationCodes.MaxLength, [1000]));
    }

    [Theory, Trait("Id", "BC-UT-655"), Trait("Rule", "BC-BR-655")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NormalizeComment_Missing_GivesRequired(string? body)
    {
        NoticeRules.NormalizeComment(body).Errors.Errors.Should().Equal(new ValidationError(0, "body", ValidationCodes.Required));
    }

    [Fact, Trait("Id", "BC-UT-653"), Trait("Rule", "BC-BR-653")]
    public void IsAuthor_OnlyForTheWriter()
    {
        NoticeRules.IsAuthor(7, 7).Should().BeTrue();
        NoticeRules.IsAuthor(7, 8).Should().BeFalse();
    }

    [Theory, Trait("Id", "BC-UT-654"), Trait("Rule", "BC-BR-654")]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public void ChangesPin_OnlyWhenTheFlagDiffers(bool current, bool requested, bool expected)
    {
        NoticeRules.ChangesPin(current, requested).Should().Be(expected);
    }
}
