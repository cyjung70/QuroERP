using QuroErp.Domain.Common;

namespace QuroErp.Domain.Sd.Customers;

/// <summary>
/// The customer name change (BC-UC-016, SD-BR-310~313). A new name no customer has renames the customer: documents refer to the
/// customer id and follow it. A new name of another customer merges the customer into that one: its documents and opening balances
/// move there and it is set not in use.
/// </summary>
public static class CustomerNameChange
{
    /// <summary>The customer is missing, the new name is blank or it is the customer's own name (SD-BR-310). Arg: property name.</summary>
    public const string InvalidCode = "SD-E-310";

    /// <summary>No customer has the new name: only the name changes (SD-BR-311).</summary>
    public const string Rename = "RENAME";

    /// <summary>Another customer has the new name: the customer is merged into it (SD-BR-312).</summary>
    public const string Merge = "MERGE";

    /// <summary>valid_flag of a customer merged into another (SD-BR-312).</summary>
    public const string ValidFlagNo = "N";

    /// <summary>The customer id property of the request, the argument of SD-E-310 for a missing customer.</summary>
    public const string CustomerIdField = "CustomerId";

    /// <summary>The new name property of the request, the argument of SD-E-310 for a blank or unchanged name.</summary>
    public const string NewNameField = "NewName";

    /// <summary>The new name trimmed and in upper case, like every customer name (SD-BR-302, SD-BR-310).</summary>
    /// <param name="currentName">The stored name of the customer; null when the customer does not exist.</param>
    /// <exception cref="DomainException">SD-E-310; SD-E-314 for a name longer than 100 characters (SD-BR-314).</exception>
    public static string NewName(string? currentName, string? newName)
    {
        if (currentName is null)
        {
            throw new DomainException(InvalidCode, CustomerIdField);
        }
        var name = Customer.NormalizeName(newName);
        if (name is null || name == Customer.NormalizeName(currentName))
        {
            throw new DomainException(InvalidCode, NewNameField);
        }
        if (name.Length > Customer.NameMaxLength)
        {
            throw new DomainException(Customer.InvalidTextCode, NewNameField, Customer.NameMaxLength);
        }
        return name;
    }

    /// <summary>RENAME when no other customer has the new name (SD-BR-311), MERGE when one has (SD-BR-312).</summary>
    /// <param name="targetCustomerId">The customer that has the new name, or null.</param>
    public static string ModeOf(long? targetCustomerId) => targetCustomerId is null ? Rename : Merge;

    /// <summary>
    /// The change is still the one the user confirmed in the preview (SD-BR-313): the same mode and the same target customer.
    /// False without a confirmed mode.
    /// </summary>
    /// <param name="targetCustomerId">The customer that has the new name now, or null.</param>
    /// <param name="expectedMode">The mode the preview showed.</param>
    /// <param name="expectedTargetCustomerId">The target customer the preview showed; null for a rename.</param>
    public static bool IsAsConfirmed(long? targetCustomerId, string? expectedMode, long? expectedTargetCustomerId) =>
        expectedMode == ModeOf(targetCustomerId) && expectedTargetCustomerId == targetCustomerId;
}
