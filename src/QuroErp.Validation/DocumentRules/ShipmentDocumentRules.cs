using QuroErp.Validation.Rules;

namespace QuroErp.Validation.DocumentRules;

/// <summary>
/// The field rules of the shipment entry (SD-UC-051) that the screen and the API both run (validation.md 2). Field names are
/// those of the screen definition and the save request.
/// </summary>
public static class ShipmentDocumentRules
{
    /// <summary>Ship-to zip code, item 14 of the shipment entry, required.</summary>
    public const string ShipZipCodeField = "shipZipCode";

    /// <summary>
    /// The header rules (row 0): the ship-to zip code is required (<see cref="ValidationCodes.Required"/>, BC-BR-683). Every error is
    /// returned at once.
    /// </summary>
    public static ValidationResult ValidateHeader(string? shipZipCode)
    {
        var result = new ValidationResult();
        RequiredRule.Check(result, 0, ShipZipCodeField, shipZipCode);
        return result;
    }
}
