using System.Globalization;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.Localization;

/// <summary>Exchange rate API client (api/bc/exchange-rates, BC-UC-024): the exchange rate screen and the rate a document takes.</summary>
public sealed class ExchangeRateApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The rate of a currency on a date (base currency per 1 unit, BC-BR-412), or null when none is entered.</summary>
    public async Task<decimal?> RateOnAsync(string currencyCode, DateOnly date, CancellationToken cancellationToken)
    {
        var rates = await SearchAsync(date, date, currencyCode, cancellationToken);
        return rates.FirstOrDefault(r => r.CurrencyCode == currencyCode && r.RateDt == date)?.Rate;
    }

    /// <summary>Rates of the period and currency (all when null), date newest first, then currency (SD-BR-908).</summary>
    public async Task<IReadOnlyList<ExchangeRateDto>> SearchAsync(
        DateOnly? from, DateOnly? to, string? currencyCode, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, WithPeriod(ExchangeRateRoutes.Base, from, to, currencyCode)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Saves the grid changes in one transaction and returns the rates of the period and currency after the save.</summary>
    /// <exception cref="ApiProblemException">
    /// 422 SD-E-907 or SD-E-906 with the row's date and currency (nothing is saved, SD-BR-905); 409 Common-E-004 for a stale row.
    /// </exception>
    public async Task<IReadOnlyList<ExchangeRateDto>> SaveAsync(
        BatchRequest<ExchangeRateSaveRow, ExchangeRateKey> request, DateOnly? from, DateOnly? to, string? currencyCode,
        CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, WithPeriod(ExchangeRateRoutes.Batch, from, to, currencyCode))
        {
            Content = JsonContent.Create(request),
        };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    private static string WithPeriod(string path, DateOnly? from, DateOnly? to, string? currencyCode)
    {
        var query = new List<string>();
        if (from is { } start)
        {
            query.Add($"from={Day(start)}");
        }
        if (to is { } end)
        {
            query.Add($"to={Day(end)}");
        }
        if (!string.IsNullOrEmpty(currencyCode))
        {
            query.Add($"currencyCode={Uri.EscapeDataString(currencyCode)}");
        }
        return query.Count == 0 ? path : $"{path}?{string.Join('&', query)}";
    }

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<IReadOnlyList<ExchangeRateDto>> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<List<ExchangeRateDto>>(cancellationToken) ?? [];
}
