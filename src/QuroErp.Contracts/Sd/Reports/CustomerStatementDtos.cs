namespace QuroErp.Contracts.Sd.Reports;

/// <summary>Customer statement report routes (SD-UC-038 customer list, SD-UC-039 statements).</summary>
public static class CustomerStatementRoutes
{
    public const string Summary = "api/sd/reports/customer-statement";

    public const string Detail = "api/sd/reports/customer-statement-detail";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// Customer statement conditions (SD-BR-807, SD-BR-821). ToDt is the period end and the as-of date of the list, today in the company
/// time zone without it; FromDt the period start of the statements, 120 days before ToDt without it (a start after the end is the
/// end). CName is the start of the customer name (any case). Rows is the most customers of the list, 200 without it. CurrencyCode
/// limits the rows to one document currency; without it every currency. CustomerIds limits the statements to the customers picked on
/// the list; without them every customer of the conditions. The list ignores CustomerIds, the statements ignore Rows.
/// </summary>
public sealed class CustomerStatementQuery
{
    public DateOnly? FromDt { get; init; }

    public DateOnly? ToDt { get; init; }

    public string? CName { get; init; }

    public int? Rows { get; init; }

    public string? CurrencyCode { get; init; }

    public long[]? CustomerIds { get; init; }
}

/// <summary>A customer of one document currency with its balance on ToDt, in that currency (SD-BR-801, SD-BR-807).</summary>
public sealed record CustomerStatementRowDto(long CustomerId, string CName, string CurrencyCode, decimal BalAmt);

/// <summary>
/// The customer list: the period it used, the rows, the balance per currency and in the base currency, each document's base amount
/// in the share of its balance (SD-BR-821).
/// </summary>
public sealed record CustomerStatementReportDto(
    DateOnly FromDt, DateOnly ToDt, string BaseCurrencyCode, IReadOnlyList<CustomerStatementRowDto> Rows,
    IReadOnlyList<CustomerStatementCurrencyTotalDto> CurrencyTotals, CustomerStatementAmountsDto BaseTotal);

/// <summary>
/// The amounts of a statement or total (SD-BR-807): the opening balance, the period's documents, receipts, discounts, applied credit
/// (a Credit Memo's own applied amount negative), what they cleared (PayAmt = RcptAmt + DcAmt + CreditAmt) and the closing balance
/// = OpeningAmt + InvAmt − PayAmt.
/// </summary>
public sealed record CustomerStatementAmountsDto(
    decimal OpeningAmt, decimal InvAmt, decimal RcptAmt, decimal DcAmt, decimal CreditAmt, decimal PayAmt, decimal ClosingAmt);

/// <summary>The closing balance by age, 30-day buckets (SD-BR-802): Current, 1–30, 31–60, 61–90, over 90.</summary>
public sealed record CustomerStatementAgingDto(decimal CurAmt, decimal OneAmt, decimal TwoAmt, decimal ThreeAmt, decimal FourAmt);

/// <summary>
/// A statement line (SD-BR-807). LineType is IV invoice, CM Credit Memo, RC receipt, CA credit applied to the invoice, CU the Credit
/// Memo's own applied amount. TypeNo is the document's number, the receipt's or the other document's of the credit; DnNo the document
/// the line belongs to. AmtDue is the document's balance on the period end (document lines only). BalAmt is the running balance.
/// </summary>
public sealed record CustomerStatementLineDto(
    string LineType, DateOnly LineDt, string TypeNo, string DnNo, DateOnly? DueDt, decimal InvAmt, decimal? AmtDue, decimal RcptAmt,
    decimal DcAmt, decimal CreditAmt, decimal PayAmt, decimal BalAmt, string? PayMethod, string? RefNo);

/// <summary>One customer's statement in one document currency (SD-BR-807, SD-BR-821).</summary>
public sealed record CustomerStatementDto(
    long CustomerId, string CName, string CurrencyCode, CustomerStatementAmountsDto Amounts, CustomerStatementAgingDto Aging,
    IReadOnlyList<CustomerStatementLineDto> Lines);

/// <summary>A currency's total (SD-BR-821).</summary>
public sealed record CustomerStatementCurrencyTotalDto(string CurrencyCode, CustomerStatementAmountsDto Amounts);

/// <summary>The statements of the period, a total per currency and the total in the base currency (SD-BR-821).</summary>
public sealed record CustomerStatementDetailDto(
    DateOnly FromDt, DateOnly ToDt, string BaseCurrencyCode, IReadOnlyList<CustomerStatementDto> Statements,
    IReadOnlyList<CustomerStatementCurrencyTotalDto> CurrencyTotals, CustomerStatementAmountsDto BaseTotal);
