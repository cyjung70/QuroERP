using System.Net;
using FluentAssertions;
using QuroErp.Contracts.Sd.Customers;

namespace QuroErp.Api.Tests.Sd.Customers;

/// <summary>
/// /api/sd/customers/uploads access (SD-UC-048). The file rules and the database behaviour are covered by the Domain tests and
/// CustomerUploadServiceTests on real PostgreSQL.
/// </summary>
public class CustomerUploadApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "SD-UC-048-T05"), Trait("Id", "SD-UT-318"), Trait("Id", "BC-UT-214")]
    public async Task CheckAndSave_WithoutFullAccessOnTheCustomerScreen_Return403()
    {
        var client = factory.NonAdmin();

        using var check = await client.PostAsync(CustomerRoutes.UploadValidate, File());
        using var save = await client.PostAsync(CustomerRoutes.Uploads, File());

        (check.StatusCode, save.StatusCode).Should().Be((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden));
    }

    [Fact, Trait("Id", "SD-UT-318")]
    public async Task Uploads_WithoutSignIn_Return401()
    {
        var client = factory.CreateClient();

        using var template = await client.GetAsync(CustomerRoutes.UploadTemplate);
        using var check = await client.PostAsync(CustomerRoutes.UploadValidate, File());

        (template.StatusCode, check.StatusCode).Should().Be((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized));
    }

    [Fact, Trait("Id", "SD-UT-315")]
    public async Task Template_IsAUtf8CsvWithTheHeaderLine()
    {
        using var response = await factory.NonAdmin().GetAsync(CustomerRoutes.UploadTemplate);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        (await response.Content.ReadAsStringAsync()).TrimStart('﻿').Should().StartWith("cName,shipName,");
    }

    private static MultipartFormDataContent File() =>
        new() { { new StringContent("cName,phone1,rep,zipCode\nACME,1,KIM,1\n"), CustomerRoutes.UploadFormField, "customers.csv" } };
}
