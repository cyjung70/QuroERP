namespace QuroErp.Validation.DocumentRules;

/// <summary>The fields <see cref="ICodeExistence"/> knows: the id of a company master row (itemId → bc_item.id).</summary>
public static class CodeFields
{
    public const string ItemId = "itemId";

    public const string CustomerId = "customerId";

    public const string VendorId = "vendorId";

    public const string WarehouseId = "warehouseId";
}

/// <summary>Sales order fields (sd_sales_order, sd_sales_order_line): lengths, decimals and the line item (SD-BR-004).</summary>
public static class SalesOrderRules
{
    public static DocumentRuleSet Set { get; } = DocumentRuleSet.Create("salesOrder")
        .HeaderTable("sd_sales_order")
        .LineTable("sd_sales_order_line")
        .LineCode(CodeFields.ItemId)
        .Build();
}

/// <summary>Shipment fields (sd_shipment, sd_shipment_line): lengths, decimals and the line item.</summary>
public static class ShipmentRules
{
    public static DocumentRuleSet Set { get; } = DocumentRuleSet.Create("shipment")
        .HeaderTable("sd_shipment")
        .LineTable("sd_shipment_line")
        .LineCode(CodeFields.ItemId)
        .Build();
}

/// <summary>Goods receipt fields (mm_goods_receipt, mm_goods_receipt_line): lengths, decimals and the line item.</summary>
public static class GoodsReceiptRules
{
    public static DocumentRuleSet Set { get; } = DocumentRuleSet.Create("goodsReceipt")
        .HeaderTable("mm_goods_receipt")
        .LineTable("mm_goods_receipt_line")
        .LineCode(CodeFields.ItemId)
        .Build();
}

/// <summary>
/// Supplier invoice fields (mm_supplier_invoice, mm_supplier_invoice_line): lengths and decimals. Its lines name goods receipt
/// lines, which the save reads and checks with the receipt (MM-BR-763).
/// </summary>
public static class SupplierInvoiceRules
{
    public static DocumentRuleSet Set { get; } = DocumentRuleSet.Create("supplierInvoice")
        .HeaderTable("mm_supplier_invoice")
        .LineTable("mm_supplier_invoice_line")
        .Build();
}
