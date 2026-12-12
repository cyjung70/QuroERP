using Microsoft.Extensions.Localization;
using Quro.Grid.Data;
using QuroErp.Contracts.Common.Codes;

namespace QuroErp.Web.Components.Screens;

/// <summary>
/// The VAT included flag of the KR sales and purchase documents (tax.md "VAT 포함·별도", BC-BR-549~553). The header checkbox
/// follows the field policy {Module}.{Screen}.TaxIncluded (KR optional, US hidden); the API stores and calculates again.
/// </summary>
public static class TaxIncludedSwitch
{
    /// <summary>The confirm message when the flag changes on a document with lines (BC-BR-551).</summary>
    public const string ConfirmKey = "Common.TaxIncluded.ConfirmChange";

    /// <summary>
    /// BC-BR-551: with lines the change is confirmed first. True keeps the change; false means the screen sets the flag back.
    /// </summary>
    public static async Task<bool> ConfirmAsync(IQuroConfirm confirm, IStringLocalizer localizer, bool hasLines) =>
        !hasLines || await confirm.ConfirmAsync(localizer[ConfirmKey]);

    /// <summary>
    /// Sets one display amount of every kept line again after the flag changed (unit prices stay, BC-BR-551). A line not
    /// changed on screen gets the amount on its object only, so it is not sent as a change; the API calculates the stored
    /// amounts of every line again on save.
    /// </summary>
    public static void Recalculate<TLine>(QuroDataSet<TLine> lines, string field, Func<TLine, decimal> amount, Action<TLine, decimal> keep)
        where TLine : class
    {
        foreach (var key in lines.RowKeys.Where(k => lines.GetState(k) != RowState.Deleted).ToList())
        {
            var line = lines.GetItem(key);
            var value = amount(line);
            if (lines.GetState(key) == RowState.Normal)
            {
                keep(line, value);
            }
            else
            {
                lines.SetValue(key, field, value);
            }
        }
    }
}

/// <summary>
/// The VAT included default of a customer or vendor (BC-BR-550): included, excluded, or empty for the company default.
/// The select keeps a code; the API takes a nullable flag.
/// </summary>
public static class TaxIncludedChoice
{
    public const string Included = "Y";
    public const string Excluded = "N";

    public static string? Code(bool? value) => value switch
    {
        true => Included,
        false => Excluded,
        null => null,
    };

    public static bool? Value(string? code) => code switch
    {
        Included => true,
        Excluded => false,
        _ => null,
    };

    /// <summary>Included and excluded; the select's empty choice is the company default.</summary>
    public static IReadOnlyList<CodeItemDto> Options(IStringLocalizer localizer) =>
    [
        new(Included, localizer["Common.TaxIncluded.Included"]),
        new(Excluded, localizer["Common.TaxIncluded.Excluded"]),
    ];
}
