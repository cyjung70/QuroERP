namespace QuroErp.Validation.DocumentRules;

/// <summary>Item master fields (bc_item, MM-BR-801, MM-BR-825).</summary>
public static class ItemRules
{
    /// <summary>
    /// Item memo2 and memo3 stay at the MM-BR-825 length 50: the dictionary field has the customer memo length 200 (SD-BR-314).
    /// </summary>
    public static DocumentRuleSet Set { get; } = DocumentRuleSet.Create("item")
        .HeaderTable("bc_item")
        .HeaderDomain("memo2", "Text50")
        .HeaderDomain("memo3", "Text50")
        .Build();
}

/// <summary>Customer master fields (bc_customer, SD-BR-314).</summary>
public static class CustomerRules
{
    public static DocumentRuleSet Set { get; } = DocumentRuleSet.Create("customer").HeaderTable("bc_customer").Build();
}

/// <summary>Vendor master fields (bc_vendor, MM-BR-856, MM-BR-859).</summary>
public static class VendorRules
{
    public static DocumentRuleSet Set { get; } = DocumentRuleSet.Create("vendor").HeaderTable("bc_vendor").Build();
}

/// <summary>
/// Warehouse master fields (bc_warehouse, MM-BR-701). The warehouse screen is a list, so each warehouse is a line (rows 1..n).
/// </summary>
public static class WarehouseRules
{
    public static DocumentRuleSet Set { get; } = DocumentRuleSet.Create("warehouse").LineTable("bc_warehouse").Build();
}
