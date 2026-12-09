namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Customer balance report routes (SD-UC-035 summary, SD-UC-036 detail).</summary>
public static class CustomerBalanceRoutes
{
    public const string Summary = "api/sd/reports/customer-balance";

    public const string Detail = "api/sd/reports/customer-balance-detail";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// Customer balance conditions (SD-BR-805, SD-BR-821). ToDt is the as-of date, today in the company time zone without it. CName is
/// the start of the customer name (any case). Rows is the most customer rows of the summary, 200 without it. CurrencyCode limits the
/// rows to one document currency; without it every currency. CustomerIds limits the detail to the customers picked on the summary;
/// without them the detail has every customer of the conditions. The summary ignores CustomerIds, the detail ignores Rows.
/// </summary>
public sealed class CustomerBalanceQuery
{
    public DateOnly? ToDt { get; init; }

    public string? CName { get; init; }

    public int? Rows { get; init; }

    public string? CurrencyCode { get; init; }

    public long[]? CustomerIds { get; init; }
}

/// <summary>
/// A document's or total's amounts on the as-of date (SD-BR-805): total, receipts, discounts, credit applied (a Credit Memo's own
/// applied amounts count negative) and the balance, which is total − receipts − discounts − credit.
/// </summary>
public sealed record CustomerBalanceAmountsDto(decimal TotAmt, decimal RcptAmt, decimal DcAmt, decimal CreditAmt, decimal BalAmt);

/// <summary>A customer of one document currency with its as-of balance, amounts in that currency (SD-BR-805, SD-BR-821).</summary>
public sealed record CustomerBalanceRowDto(long CustomerId, string CName, string CurrencyCode, CustomerBalanceAmountsDto Amounts);

/// <summary>
/// A document of the detail with an as-of balance (SD-BR-805): Type is the invoice type (CM for a Credit Memo, whose amounts are
/// negative); CumAmt is the running balance of the customer in that currency, its last value the customer's summary row.
/// </summary>
public sealed record CustomerBalanceDetailRowDto(
    long SalesInvoiceId, long CustomerId, string CName, string Type, string DnNo, DateOnly DnDt, string CurrencyCode,
    CustomerBalanceAmountsDto Amounts, decimal CumAmt);

/// <summary>A currency's total of the rows (SD-BR-821).</summary>
public sealed record CustomerBalanceCurrencyTotalDto(string CurrencyCode, CustomerBalanceAmountsDto Amounts);

/// <summary>
/// The report: the as-of date it used, the rows, a total per currency and the total in the base currency, each document's base
/// amount in the share of its balance (SD-BR-821).
/// </summary>
public sealed record CustomerBalanceReportDto<TRow>(
    DateOnly ToDt, string BaseCurrencyCode, IReadOnlyList<TRow> Rows, IReadOnlyList<CustomerBalanceCurrencyTotalDto> CurrencyTotals,
    CustomerBalanceAmountsDto BaseTotal);
