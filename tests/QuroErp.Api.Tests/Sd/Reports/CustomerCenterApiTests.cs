using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/customer-center (TASK-SD-057, SD-UC-046): the screen permission, the rows and the conditions passed on. The
/// rules are covered by CustomerCenterReportTests and on real PostgreSQL by CustomerCenterRepositoryTests.
/// </summary>
public class CustomerCenterApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Route = CustomerCenterRoutes.Base;

    private InMemoryCustomerCenterRepository Repository =>
        (InMemoryCustomerCenterRepository)factory.Services.GetRequiredService<ICustomerCenterRepository>();

    [Fact, Trait("Id", "SD-UT-812"), Trait("Id", "SD-UT-308"), Trait("Id", "SD-UC-046-T01"), Trait("Rule", "SD-BR-812")]
    public async Task Rows_GiveEachCustomerByName_WithItsArBalance_AndContacts()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<CustomerCenterRowDto>>(Route + "?validFlag=ALL");

        rows!.Select(r => (r.CustomerId, r.CName, r.CurrencyCode, r.AmtDue)).Should().Equal(
            (1L, "ALPHA TRADING", "KRW", 460m), (2L, "BETA STORES", "USD", 0m), (3L, "OLD MART", "KRW", 75m));
        rows![0].Should().Be(new CustomerCenterRowDto(
            1, "ALPHA TRADING", "KRW", 460m, "214-555-0100", null, "KIM", "10 ELM ST SUITE 5", "DALLAS", "TX", "75001", null, "LEE"));
    }

    [Fact, Trait("Id", "SD-UT-812"), Trait("Id", "SD-UC-046-T02"), Trait("Rule", "SD-BR-812")]
    public async Task TheConditions_AreTrimmed_TheNameInUpperCase_AndUsedByDefault200Rows()
    {
        var client = await factory.AdminAsync();

        await client.GetFromJsonAsync<List<CustomerCenterRowDto>>($"{Route}?customerName=%20alp&phone=%20555-01%20&address=elm&validFlag=y");
        Repository.LastFilter.Should().Be(new CustomerCenterFilter("ALP", "555-01", "elm", "Y", 200));

        var all = await client.GetFromJsonAsync<List<CustomerCenterRowDto>>($"{Route}?validFlag=N");
        all!.Select(r => r.CName).Should().Equal("OLD MART");
    }

    [Theory, Trait("Id", "SD-UT-812"), Trait("Id", "SD-UC-046-T03"), Trait("Rule", "SD-BR-812")]
    [InlineData("&rows=2", 2, new[] { "ALPHA TRADING", "BETA STORES" })]
    [InlineData("&rows=0", 200, new[] { "ALPHA TRADING", "BETA STORES", "OLD MART" })]
    [InlineData("", 200, new[] { "ALPHA TRADING", "BETA STORES", "OLD MART" })]
    public async Task TheRowLimit_IsOfCustomers(string rows, int limit, string[] names)
    {
        var client = await factory.AdminAsync();

        var result = await client.GetFromJsonAsync<List<CustomerCenterRowDto>>($"{Route}?validFlag=ALL{rows}");

        result!.Select(r => r.CName).Should().Equal(names);
        Repository.LastFilter!.Rows.Should().Be(limit);
    }

    [Fact, Trait("Id", "SD-UT-812"), Trait("Id", "SD-UC-046-T04")]
    public async Task PdfAndXlsx_AreFiles()
    {
        var client = await factory.AdminAsync();

        using var xlsx = await client.GetAsync(Route + CustomerCenterRoutes.XlsxSuffix + "?validFlag=ALL");

        xlsx.StatusCode.Should().Be(HttpStatusCode.OK);
        xlsx.Content.Headers.ContentType!.MediaType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        xlsx.Content.Headers.ContentDisposition!.FileName.Should().Be("customer-center.xlsx");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Route, Route + CustomerCenterRoutes.PdfSuffix, Route + CustomerCenterRoutes.XlsxSuffix })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
