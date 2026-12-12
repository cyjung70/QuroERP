namespace QuroErp.Contracts.Bc.CustomerNames;

/// <summary>Customer name change API routes (BC-UC-016).</summary>
public static class CustomerNameChangeRoutes
{
    /// <summary>POST runs the change (<see cref="ChangeCustomerNameRequest"/>).</summary>
    public const string Base = "api/bc/change-customer-name";

    /// <summary>GET {Base}/preview?customerId=&amp;newName=: what the change would do; nothing is changed (SD-BR-313).</summary>
    public const string Preview = "preview";
}

/// <summary>
/// The customer's documents by kind (SD-BR-313): sales orders, shipments, invoices and Credit Memos, receipts and opening balances.
/// </summary>
public sealed record CustomerNameChangeCountsDto(int SalesOrders, int Shipments, int Invoices, int Receipts, int OpeningBalances);

/// <summary>
/// What the change would do (SD-BR-313). Mode is RENAME or MERGE; NewName is the normalized name (SD-BR-302); TargetCustomerId is
/// the customer that has the new name in MERGE mode. Counts are the customer's documents: they keep following the customer in
/// RENAME mode and move to the target customer in MERGE mode.
/// </summary>
public sealed record CustomerNameChangePreviewDto(string Mode, string NewName, long? TargetCustomerId, CustomerNameChangeCountsDto Counts);

/// <summary>
/// Runs the change for the customer (SD-BR-310~313). ExpectedMode and ExpectedTargetCustomerId are the Mode and TargetCustomerId
/// of the preview the user confirmed; when they no longer hold, or ExpectedMode is missing, nothing changes (409 Common-E-004).
/// </summary>
public sealed record ChangeCustomerNameRequest
{
    public long CustomerId { get; init; }

    public string? NewName { get; init; }

    public string? ExpectedMode { get; init; }

    public long? ExpectedTargetCustomerId { get; init; }
}

/// <summary>The change done: its mode and the documents renamed with the customer (RENAME) or moved to the target (MERGE).</summary>
public sealed record CustomerNameChangeResultDto(string Mode, CustomerNameChangeCountsDto Counts);
