using QuroErp.Contracts.Bc.Tax;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>
/// US tax area header on the tax area screen (BC-UC-029). <see cref="TaxAreaDto"/> is immutable, so the frame binds to this.
/// The find dialog rows also carry the rate valid today.
/// </summary>
public sealed class TaxAreaHeader
{
    public long Id { get; set; }

    /// <summary>Up to 20 characters, unique in the company (BC-BR-511).</summary>
    public string? TaxAreaCode { get; set; }

    /// <summary>The county and city the area covers (BC-BR-511).</summary>
    public string? TaxAreaName { get; set; }

    /// <summary>A STATE code (BC-BR-511).</summary>
    public string? StateCode { get; set; }

    /// <summary>Find dialog only: start date of the rate valid today, null when no line has started yet.</summary>
    public DateOnly? EffectiveFrom { get; set; }

    /// <summary>Find dialog only: the combined rate valid today.</summary>
    public decimal? Rate { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>The tax area response has only the update time.</summary>
    public QuroAudit ToAudit() => new(null, null, null, UpdatedAt);

    /// <summary>A row of the find dialog: code, name, state and the rate valid today.</summary>
    public static TaxAreaHeader From(TaxAreaSummaryDto area) => new()
    {
        Id = area.Id,
        TaxAreaCode = area.TaxAreaCode,
        TaxAreaName = area.TaxAreaName,
        StateCode = area.StateCode,
        EffectiveFrom = area.EffectiveFrom,
        Rate = area.Rate,
    };

    public static TaxAreaHeader From(TaxAreaDto area) => new()
    {
        Id = area.Id,
        TaxAreaCode = area.TaxAreaCode,
        TaxAreaName = area.TaxAreaName,
        StateCode = area.StateCode,
        UpdatedAt = area.UpdatedAt,
    };

    /// <summary>The save request: the kept lines replace the stored ones (BC-BR-512). The server checks every field again.</summary>
    public SaveTaxAreaRequest ToRequest(bool isNew, IEnumerable<TaxAreaLine> lines) =>
        new(
            Clean(TaxAreaCode)?.ToUpperInvariant(),
            Clean(TaxAreaName),
            Clean(StateCode),
            [.. lines.Select(l => new SaveTaxAreaRateRow(l.EffectiveFrom, l.Rate))],
            isNew ? null : UpdatedAt);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>A rate line of the tax area grid (bc.tax-area.entry): the combined rate in percent from a start date (BC-BR-512).</summary>
public sealed class TaxAreaLine
{
    public DateOnly? EffectiveFrom { get; set; }

    /// <summary>State, county, city and district rates together, 0 to under 100, 4 decimals.</summary>
    public decimal? Rate { get; set; }

    public static TaxAreaLine From(TaxAreaRateDto rate) => new() { EffectiveFrom = rate.EffectiveFrom, Rate = rate.Rate };
}
