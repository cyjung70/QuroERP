using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/credit-memo-reason (TASK-SD-015, SD-UC-010): the screen permission, the rows, the conditions passed on and
/// the XLSX of the same rows (SD-BR-969). The rules are covered by CreditMemoReasonReportTests and on real PostgreSQL by
/// CreditMemoReasonRepositoryTests.
/// </summary>
public class CreditMemoReasonApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Route = CreditMemoReasonRoutes.Base;
    private const string Period = "fromDt=2026-10-10&toDt=2026-12-09";

    private InMemoryCreditMemoReasonRepository Repository =>
        (InMemoryCreditMemoReasonRepository)factory.Services.GetRequiredService<ICreditMemoReasonRepository>();

    [Fact, Trait("Id", "SD-UT-964"), Trait("Rule", "SD-BR-964")]
    public async Task Summary_ReturnsOneRowPerCustomer_WithTheReasonCountsAndThePositiveAmount()
    {
        var client = await factory.AdminAsync();

        var all = await client.GetFromJsonAsync<List<CreditMemoReasonRowDto>>($"{Route}?{Period}");
        var alpha = await client.GetFromJsonAsync<List<CreditMemoReasonRowDto>>($"{Route}?{Period}&cName=al");

        all.Should().Equal(
            new CreditMemoReasonRowDto(10, "ALPHA TRADING", 2, 0, 0, 1, 0, 0, 0, 0, 150m),
            new CreditMemoReasonRowDto(20, "BETA STORES", 0, 0, 0, 0, 0, 0, 0, 1, 30m));
        alpha!.Select(r => r.CustomerId).Should().Equal(10L);
        Repository.LastFilter.Should().Be(new CreditMemoReasonFilter(new(2026, 10, 10), new(2026, 12, 9), "AL"));
    }

    [Fact, Trait("Id", "SD-UC-010-T02"), Trait("Rule", "SD-BR-964")]
    public async Task WithoutDates_ThePeriodIsTheLast60Days()
    {
        var client = await factory.AdminAsync();

        await client.GetFromJsonAsync<List<CreditMemoReasonRowDto>>(Route);

        Repository.LastFilter!.To.Should().Be(Repository.LastFilter.From.AddDays(60));
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Route, Route + CreditMemoReasonRoutes.PdfSuffix, Route + CreditMemoReasonRoutes.XlsxSuffix })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact, Trait("Id", "SD-UT-969"), Trait("Rule", "SD-BR-969")]
    public async Task Xlsx_HasTheSameRowsAsTheScreen()
    {
        var client = await factory.AdminAsync();

        using var response = await client.GetAsync($"{Route}{CreditMemoReasonRoutes.XlsxSuffix}?{Period}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().Be("credit-memo-reason.xlsx");
        using var book = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
        book.Worksheets.Single().CellsUsed().Select(c => c.GetString()).Should().Contain(["ALPHA TRADING", "BETA STORES"]);
    }
}
