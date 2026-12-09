namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Open balance report routes (SD-UC-041).</summary>
public static class OpenBalanceRoutes
{
    public const string Report = "api/sd/reports/open-balance";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// Open balance conditions (SD-BR-809, SD-BR-821). CustomerId is required (400 Common-E-005 without it, 404 Common-E-006 when the
/// company has no such customer). CurrencyCode limits the rows to one document currency; without it every currency.
/// </summary>
public sealed class OpenBalanceQuery
{
    public long? CustomerId { get; init; }

    public string? CurrencyCode { get; init; }
}

/// <summary>
/// The amounts of a row or total (SD-BR-809): the document total, payment (receipts), discount, applied credit and the current
/// balance, so that TotAmt − PayAmt − DcAmt − CreditAmt = BalAmt. A Credit Memo's amounts are negative, its own applied amount too.
/// </summary>
public sealed record OpenBalanceAmountsDto(decimal TotAmt, decimal PayAmt, decimal DcAmt, decimal CreditAmt, decimal BalAmt);

/// <summary>An invoice or Credit Memo (Type CM) with a current balance (SD-BR-809).</summary>
public sealed record OpenBalanceRowDto(
    long SalesInvoiceId, string Type, string DnNo, DateOnly DnDt, string CurrencyCode, OpenBalanceAmountsDto Amounts);

/// <summary>A currency's total of the rows (SD-BR-821).</summary>
public sealed record OpenBalanceCurrencyTotalDto(string CurrencyCode, OpenBalanceAmountsDto Amounts);

/// <summary>
/// The report of one customer: the rows by currency and document date, a total per currency and the total in the base currency,
/// each document's base amount in the share of the amount to its total (SD-BR-821). The balance total of a currency is the customer's
/// AR balance in it (SD-BR-308).
/// </summary>
public sealed record OpenBalanceReportDto(
    long CustomerId, string CName, string BaseCurrencyCode, IReadOnlyList<OpenBalanceRowDto> Rows,
    IReadOnlyList<OpenBalanceCurrencyTotalDto> CurrencyTotals, OpenBalanceAmountsDto BaseTotal);
