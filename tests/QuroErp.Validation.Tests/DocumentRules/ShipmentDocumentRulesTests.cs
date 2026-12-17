using FluentAssertions;
using QuroErp.Validation.DocumentRules;

namespace QuroErp.Validation.Tests.DocumentRules;

/// <summary>The shipment entry rules the screen and the API share (validation.md 2): item 14, the ship-to zip code, is required.</summary>
public class ShipmentDocumentRulesTests
{
    [Theory, Trait("Id", "BC-UT-683")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateHeader_EmptyShipZipCode_IsRequiredOnRowZero(string? zip) =>
        ShipmentDocumentRules.ValidateHeader(zip).Errors.Should().Equal(new ValidationError(0, "shipZipCode", ValidationCodes.Required));

    [Fact, Trait("Id", "BC-UT-683")]
    public void ValidateHeader_WithShipZipCode_IsValid() => ShipmentDocumentRules.ValidateHeader("75001").IsValid.Should().BeTrue();
}
