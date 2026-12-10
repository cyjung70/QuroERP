using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Sd.Reports;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// GET /api/sd/reports/customer-list (TASK-SD-058, SD-UC-047): the screen permission, the rows and the conditions passed on. The
/// rules are covered by CustomerListReportTests and on real PostgreSQL by CustomerListRepositoryTests.
/// </summary>
public class CustomerListApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Route = CustomerListRoutes.Base;

    private InMemoryCustomerListRepository Repository =>
        (InMemoryCustomerListRepository)factory.Services.GetRequiredService<ICustomerListRepository>();

    [Fact, Trait("Id", "SD-UT-813"), Trait("Id", "SD-UT-308"), Trait("Id", "SD-UC-047-T01"), Trait("Rule", "SD-BR-813")]
    public async Task Rows_GiveEachCustomerByName_WithItsArBalance_ContactsAndAddress()
    {
        var client = await factory.AdminAsync();

        var rows = await client.GetFromJsonAsync<List<CustomerListRowDto>>(Route + "?validFlag=ALL");

        rows!.Select(r => (r.CustomerId, r.CName, r.CurrencyCode, r.AmtDue)).Should().Equal(
            (1L, "ALPHA TRADING", "KRW", 460m), (2L, "BETA STORES", "USD", 0m), (3L, "OLD MART", "KRW", 75m));
        rows![0].Should().Be(new CustomerListRowDto(
            1, "ALPHA TRADING", "KRW", 460m, "LEE", "214-555-0100", null, null, "10 ELM ST", "SUITE 5", "DALLAS", "TX", "75001", "KIM"));
    }

    [Fact, Trait("Id", "SD-UT-813"), Trait("Id", "SD-UC-047-T02"), Trait("Rule", "SD-BR-813")]
    public async Task TheConditions_AreTrimmed_TheNameInUpperCase_AndTheUseFlagFilters()
    {
        var client = await factory.AdminAsync();

        await client.GetFromJsonAsync<List<CustomerListRowDto>>($"{Route}?customerName=%20alp&validFlag=y");
        Repository.LastFilter.Should().Be(new CustomerListFilter("ALP", "Y", 200));

        var used = await client.GetFromJsonAsync<List<CustomerListRowDto>>($"{Route}?validFlag=Y");
        used!.Select(r => r.CName).Should().Equal("ALPHA TRADING", "BETA STORES");
        var notUsed = await client.GetFromJsonAsync<List<CustomerListRowDto>>($"{Route}?validFlag=N");
        notUsed!.Select(r => r.CName).Should().Equal("OLD MART");
    }

    [Theory, Trait("Id", "SD-UT-813"), Trait("Rule", "SD-BR-813")]
    [InlineData("&rows=2", 2, new[] { "ALPHA TRADING", "BETA STORES" })]
    [InlineData("&rows=0", 200, new[] { "ALPHA TRADING", "BETA STORES", "OLD MART" })]
    [InlineData("", 200, new[] { "ALPHA TRADING", "BETA STORES", "OLD MART" })]
    public async Task TheRowLimit_IsOfCustomers(string rows, int limit, string[] names)
    {
        var client = await factory.AdminAsync();

        var result = await client.GetFromJsonAsync<List<CustomerListRowDto>>($"{Route}?validFlag=ALL{rows}");

        result!.Select(r => r.CName).Should().Equal(names);
        Repository.LastFilter!.Rows.Should().Be(limit);
    }

    [Fact, Trait("Id", "SD-UT-813"), Trait("Id", "SD-UC-047-T03")]
    public async Task Xlsx_IsAFile()
    {
        var client = await factory.AdminAsync();

        using var xlsx = await client.GetAsync(Route + CustomerListRoutes.XlsxSuffix + "?validFlag=ALL");

        xlsx.StatusCode.Should().Be(HttpStatusCode.OK);
        xlsx.Content.Headers.ContentType!.MediaType.Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        xlsx.Content.Headers.ContentDisposition!.FileName.Should().Be("customer-list.xlsx");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task WithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        var client = factory.NonAdmin();

        foreach (var path in new[] { Route, Route + CustomerListRoutes.PdfSuffix, Route + CustomerListRoutes.XlsxSuffix })
        {
            (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await factory.CreateClient().GetAsync(Route)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
