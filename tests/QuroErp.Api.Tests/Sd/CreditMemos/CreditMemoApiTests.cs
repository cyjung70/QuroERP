using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Sd.CreditMemos;

namespace QuroErp.Api.Tests.Sd.CreditMemos;

/// <summary>
/// /api/sd/credit-memos access (SD-UC-004, BC-BR-214). The rules and the database behaviour are covered by the Domain tests and the
/// CreditMemoServiceTests on real PostgreSQL; these check that the screen guards every route before anything is read.
/// </summary>
public class CreditMemoApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly SaveCreditMemoRequest Memo = new(1, new DateOnly(2026, 11, 5), null, null, null, [], null);

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Routes_WithoutTheScreen_Return403()
    {
        var client = factory.NonAdmin();
        var at = DateTimeOffset.UtcNow;

        var responses = new[]
        {
            await client.GetAsync(CreditMemoRoutes.Base),
            await client.GetAsync($"{CreditMemoRoutes.Base}/1"),
            await client.PostAsJsonAsync(CreditMemoRoutes.Base, Memo),
            await client.PutAsJsonAsync($"{CreditMemoRoutes.Base}/1", Memo),
            await client.DeleteAsync($"{CreditMemoRoutes.Base}/1?updatedAt={Uri.EscapeDataString(at.ToString("O"))}"),
            await client.GetAsync($"{CreditMemoRoutes.Base}/1/{CreditMemoRoutes.PrintCreditMemo}"),
            await client.GetAsync($"{CreditMemoRoutes.Base}/1/{CreditMemoRoutes.PrintTaxInvoice}"),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task List_WithoutSignIn_Returns401()
    {
        using var response = await factory.CreateClient().GetAsync(CreditMemoRoutes.Base);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
