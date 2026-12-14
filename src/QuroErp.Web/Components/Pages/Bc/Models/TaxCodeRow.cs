using QuroErp.Contracts.Bc.Tax;
using QuroErp.Contracts.Common;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>A grid row on the tax code screen (BC-UC-028). The tax code is entered only on a new row.</summary>
public sealed class TaxCodeRow
{
    /// <summary>Kind whose rate is entered on the code (BC-BR-503).</summary>
    public const string VatStandard = "VAT_STANDARD";

    /// <summary>Kind that takes the rate of its tax area (BC-BR-503).</summary>
    public const string SalesTax = "SALES_TAX";

    /// <summary>The VAT_STANDARD rate when none is entered (BC-BR-503).</summary>
    public const decimal DefaultVatRate = 10m;

    public long Id { get; set; }
    public string? TaxCode { get; set; }

    /// <summary>Name by language code, with a key for every language in use. A blank name means no translation in that language.</summary>
    public Dictionary<string, string?> Names { get; set; } = [];

    /// <summary>The en name, as a grid column (<see cref="LanguageNames"/>).</summary>
    public string? NameEn { get => Names.GetValueOrDefault("en"); set => LanguageNames.Set(Names, "en", value); }

    /// <summary>The ko name, as a grid column (<see cref="LanguageNames"/>).</summary>
    public string? NameKo { get => Names.GetValueOrDefault("ko"); set => LanguageNames.Set(Names, "ko", value); }

    public string? TaxKind { get; set; }

    /// <summary>Percentage (10 = 10%); entered for VAT_STANDARD only, 0 for the other kinds.</summary>
    public decimal? Rate { get; set; }

    /// <summary>Code of the tax area of a SALES_TAX code (BC-BR-503); the id is found from the code when the row is saved.</summary>
    public string? TaxAreaCode { get; set; }

    /// <summary>Name of the tax area, read only.</summary>
    public string? TaxAreaName { get; set; }

    public bool UseYn { get; set; } = true;

    /// <summary>A document uses the code: its kind, rate and tax area do not change and it is not deleted (BC-BR-506).</summary>
    public bool InUseByDocuments { get; set; }

    /// <summary>The row's updatedAt when it was read; null for a new row.</summary>
    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>A new row in use, with an empty name in every language in use.</summary>
    public static TaxCodeRow New(IEnumerable<string> languages) => new() { Names = languages.ToDictionary(l => l, _ => (string?)null) };

    /// <summary>
    /// A loaded row with the names of the languages in use only. Names in other languages are not sent back, so a save keeps them
    /// (BC-BR-405).
    /// </summary>
    /// <param name="areaName">The name of a tax area by its code, or null when it is not known.</param>
    public static TaxCodeRow From(TaxCodeDto dto, IEnumerable<string> languages, Func<string, string?> areaName) =>
        new()
        {
            Id = dto.Id,
            TaxCode = dto.TaxCode,
            Names = languages.ToDictionary(l => l, l => dto.Names.GetValueOrDefault(l)),
            TaxKind = dto.TaxKind,
            Rate = dto.Rate,
            TaxAreaCode = dto.TaxAreaCode,
            TaxAreaName = dto.TaxAreaCode is { } code ? areaName(code) : null,
            UseYn = dto.UseYn,
            InUseByDocuments = dto.InUseByDocuments,
            UpdatedAt = dto.UpdatedAt,
        };

    /// <summary>
    /// Grid changes as one batch request. Loaded rows always have updatedAt. The rate goes for VAT_STANDARD only and the tax area
    /// for SALES_TAX only; price included is never sent, it is chosen on the document (BC-BR-504). The API checks every value.
    /// </summary>
    /// <param name="areaId">The id of a tax area by its code, or null when it is not known (the API answers BC-E-503).</param>
    public static BatchRequest<TaxCodeSaveRow, TaxCodeKey> ToRequest(BatchChanges<TaxCodeRow> changes, Func<string, long?> areaId) =>
        new(
            [.. changes.Added.Select(r => SaveRow(r, null, null, areaId))],
            [.. changes.Updated.Select(r => SaveRow(r, r.Id, r.UpdatedAt, areaId))],
            [.. changes.Deleted.Select(r => new TaxCodeKey(r.Id, r.UpdatedAt!.Value))]);

    private static TaxCodeSaveRow SaveRow(TaxCodeRow row, long? id, DateTimeOffset? updatedAt, Func<string, long?> areaId) =>
        new(
            id,
            row.TaxCode,
            row.TaxKind,
            row.TaxKind == VatStandard ? row.Rate : null,
            row.TaxKind == SalesTax && !string.IsNullOrWhiteSpace(row.TaxAreaCode) ? areaId(row.TaxAreaCode.Trim()) : null,
            null,
            row.UseYn,
            row.Names,
            updatedAt);
}
