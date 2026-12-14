using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>A grid row on the exchange rate screen (BC-UC-024). Date and currency may change on a saved row (SD-BR-906).</summary>
public sealed class ExchangeRateRow
{
    public long Id { get; set; }
    public DateOnly? RateDt { get; set; }
    public string? CurrencyCode { get; set; }

    /// <summary>The base currency amount per 1 unit of the currency (SD-BR-907).</summary>
    public decimal? Rate { get; set; }

    /// <summary>The row's updatedAt when it was read; null for a new row.</summary>
    public DateTimeOffset? UpdatedAt { get; set; }

    public static ExchangeRateRow From(ExchangeRateDto dto) =>
        new() { Id = dto.Id, RateDt = dto.RateDt, CurrencyCode = dto.CurrencyCode, Rate = dto.Rate, UpdatedAt = dto.UpdatedAt };

    /// <summary>Grid changes as one batch request. Loaded rows always have updatedAt; the API normalizes and checks every value.</summary>
    public static BatchRequest<ExchangeRateSaveRow, ExchangeRateKey> ToRequest(BatchChanges<ExchangeRateRow> changes) =>
        new(
            [.. changes.Added.Select(r => new ExchangeRateSaveRow(null, r.RateDt, r.CurrencyCode, r.Rate, null))],
            [.. changes.Updated.Select(r => new ExchangeRateSaveRow(r.Id, r.RateDt, r.CurrencyCode, r.Rate, r.UpdatedAt))],
            [.. changes.Deleted.Select(r => new ExchangeRateKey(r.Id, r.UpdatedAt!.Value))]);
}
