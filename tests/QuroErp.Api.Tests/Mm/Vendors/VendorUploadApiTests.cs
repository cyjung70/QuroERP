using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using QuroErp.Contracts.Mm.Vendors;
using QuroErp.Domain.Mm.Vendors;

namespace QuroErp.Api.Tests.Mm.Vendors;

/// <summary>/api/mm/vendors/uploads (MM-UC-028). The factory company is KR and has the vendors ACME and BETA.</summary>
public class VendorUploadApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Header = "VName,Phone1,ZipCode,TaxPartyType,Terms,State,CurrencyCode";

    private const string ValidUrl = VendorUploadRoutes.Base + "/" + VendorUploadRoutes.Validate;

    private static MultipartFormDataContent Form(string csv) => Form(Encoding.UTF8.GetBytes(csv));

    private static MultipartFormDataContent Form(byte[] content)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return new MultipartFormDataContent { { file, VendorUploadRoutes.FileFormField, "vendors.csv" } };
    }

    private static string Csv(params string[] rows) => string.Join("\r\n", [Header, .. rows]);

    [Fact, Trait("Id", "MM-UT-860"), Trait("Rule", "MM-BR-860")]
    public async Task Template_ReturnsTheHeaderOnlyCsv_ToAnySignedInUser()
    {
        using var response = await factory.NonAdmin().GetAsync(VendorUploadRoutes.Base + "/" + VendorUploadRoutes.Template);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var text = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()).TrimStart('﻿');
        text.Should().StartWith("VName,Contact,Contact2,Phone1").And.EndWith("BusinessItem\r\n");
        VendorUploadRoutes.MaxBytes.Should().Be(VendorUpload.MaxBytes);
        VendorUploadRoutes.MaxRows.Should().Be(VendorUpload.MaxRows);
    }

    [Fact, Trait("Id", "MM-UC-028-T05"), Trait("Id", "MM-UT-863"), Trait("Rule", "MM-BR-863")]
    public async Task ValidateAndSave_WithoutFullAccess_Return403()
    {
        var client = factory.NonAdmin();

        using var validate = await client.PostAsync(ValidUrl, Form(Csv("NEW ONE,555,1,INDIVIDUAL,,,")));
        using var save = await client.PostAsync(VendorUploadRoutes.Base, Form(Csv("NEW ONE,555,1,INDIVIDUAL,,,")));

        validate.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        save.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        factory.Vendors.Count.Should().Be(2);
    }

    [Theory, Trait("Id", "MM-UC-028-T01"), Trait("Id", "MM-UT-860"), Trait("Rule", "MM-BR-860")]
    [InlineData("VName,Phone1\r\nNEW,555", "MissingColumn", "ZipCode")]
    [InlineData("VName,Phone1,ZipCode,Nickname\r\nNEW,555,1,x", "UnknownColumn", "Nickname")]
    public async Task Validate_AWrongHeader_Returns400MmE860_WithoutRowChecks(string csv, string problem, string column)
    {
        var client = await factory.AdminAsync();

        using var response = await client.PostAsync(ValidUrl, Form(csv));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.ReadProblemAsync();
        body.GetProperty("code").GetString().Should().Be("MM-E-860");
        body.GetProperty("args")[0].GetString().Should().Be(problem);
        body.GetProperty("args")[1].GetString().Should().Be(column);
    }

    [Fact, Trait("Id", "MM-UC-028-T01"), Trait("Id", "MM-UT-860"), Trait("Rule", "MM-BR-860")]
    public async Task SaveAndValidate_AFileOverTheSizeLimit_OrNoFile_Return400MmE860()
    {
        var client = await factory.AdminAsync();
        var tooLarge = Encoding.UTF8.GetBytes(Csv("NEW,555,1,INDIVIDUAL,,,") + "\r\n" + new string(' ', VendorUploadRoutes.MaxBytes));

        using var large = await client.PostAsync(VendorUploadRoutes.Base, Form(tooLarge));
        using var none = await client.PostAsync(ValidUrl, new MultipartFormDataContent { { new StringContent("x"), "other" } });

        large.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await large.ReadProblemAsync()).GetProperty("args")[0].GetString().Should().Be("TooLarge");
        none.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await none.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("MM-E-860");
        factory.Vendors.Count.Should().Be(2);
    }

    [Fact, Trait("Id", "MM-UC-028-T02"), Trait("Id", "MM-UT-862"), Trait("Rule", "MM-BR-862"), Trait("Rule", "MM-BR-855")]
    public async Task OneErrorRow_ValidateListsIt_AndSaveReturns400_SavingNothing()
    {
        await using var own = new ApiFactory();
        var client = await own.AdminAsync();
        var csv = Csv("NEW ONE,555,1,INDIVIDUAL,NET_60,CA,", "NEW TWO,556,2,INDIVIDUAL,NET 99,,", "NEW THREE,557,3,INDIVIDUAL,,,");

        var check = await (await client.PostAsync(ValidUrl, Form(csv))).Content.ReadFromJsonAsync<VendorUploadCheckDto>();
        using var save = await client.PostAsync(VendorUploadRoutes.Base, Form(csv));

        check!.RowCount.Should().Be(3);
        check.Code.Should().Be("MM-E-862");
        var error = check.Errors.Should().ContainSingle().Which;
        error.Should().BeEquivalentTo(new VendorUploadErrorDto(2, "Terms", "NET 99", "Common-E-002", ["TERMS", "NET 99"]));
        save.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await save.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("MM-E-862");
        problem.GetProperty("args")[0].GetInt32().Should().Be(1);
        var saved = problem.GetProperty("errors")[0];
        (saved.GetProperty("row").GetInt32(), saved.GetProperty("column").GetString(), saved.GetProperty("reason").GetString())
            .Should().Be((2, "Terms", "Common-E-002"));
        own.Vendors.Count.Should().Be(2, "no row is saved while any row has an error");
    }

    [Fact, Trait("Id", "MM-UC-028-T03"), Trait("Id", "MM-UT-861"), Trait("Rule", "MM-BR-861"), Trait("Rule", "MM-BR-852")]
    public async Task Validate_ExistingAndInFileDuplicateNames_AreErrors()
    {
        var client = await factory.AdminAsync();
        var csv = Csv(" acme ,555,1,INDIVIDUAL,,,", "NEW ONE,556,2,INDIVIDUAL,,,", "new one,557,3,INDIVIDUAL,,,");

        var check = await (await client.PostAsync(ValidUrl, Form(csv))).Content.ReadFromJsonAsync<VendorUploadCheckDto>();

        check!.Errors.Select(e => (e.Row, e.Column, e.Value, e.Reason)).Should().Equal(
            (1, "VName", " acme ", "MM-E-852"), (3, "VName", "new one", "MM-E-852"));
        check.Errors.Select(e => e.Args[0]).Should().Equal("ACME", "NEW ONE");
        factory.Vendors.Count.Should().Be(2, "validate saves nothing");
    }

    [Fact, Trait("Id", "MM-UT-861"), Trait("Rule", "MM-BR-861"), Trait("Rule", "MM-BR-872"), Trait("Rule", "BC-BR-415")]
    public async Task Validate_RowsTheVendorScreenWouldReject_AreErrorsOnTheirColumns()
    {
        var client = await factory.AdminAsync();
        var csv = Csv("NEW ONE,,1,INDIVIDUAL,,,", "NEW TWO,556,2,,,,", "NEW THREE,557,3,INDIVIDUAL,,,EUR", "NEW FOUR,558,4,INDIVIDUAL,,ZZ,");

        var check = await (await client.PostAsync(ValidUrl, Form(csv))).Content.ReadFromJsonAsync<VendorUploadCheckDto>();

        check!.Errors.Select(e => (e.Row, e.Column, e.Reason)).Should().Equal(
            (1, "Phone1", "MM-E-851"), (2, "TaxPartyType", "MM-E-872"), (3, "CurrencyCode", "BC-E-415"), (4, "State", "Common-E-002"));
    }

    [Fact, Trait("Id", "MM-UC-028-T04"), Trait("Id", "MM-UT-862"), Trait("Rule", "MM-BR-862"), Trait("Rule", "MM-BR-861")]
    public async Task Save_AValidFile_CreatesEveryRow_AndTheMasterListShowsThem()
    {
        await using var own = new ApiFactory();
        var client = await own.AdminAsync();
        var csv = Csv("new one,555,1,individual,NET_60,CA,", "", "New Two,556,2,INDIVIDUAL,,,");

        var check = await (await client.PostAsync(ValidUrl, Form(csv))).Content.ReadFromJsonAsync<VendorUploadCheckDto>();
        using var save = await client.PostAsync(VendorUploadRoutes.Base, Form(csv));
        var list = await client.GetFromJsonAsync<VendorListDto>(VendorRoutes.Base + "?vName=new");

        (check!.RowCount, check.Errors.Count, check.Code).Should().Be((2, 0, null));
        save.StatusCode.Should().Be(HttpStatusCode.OK);
        (await save.Content.ReadFromJsonAsync<VendorUploadResultDto>())!.CreatedCount.Should().Be(2);
        list!.Items.Select(v => v.VName).Should().Equal("NEW ONE", "NEW TWO");
        var one = list.Items[0];
        (one.Terms, one.ValidFlag, one.Country, one.VendorPrice, one.TaxPartyType).Should().Be(
            ("NET_60", "Y", "USA", "NEW ONE", "INDIVIDUAL"));
        one.State.Should().BeNull("State is HIDDEN in KR, so the master list does not show it (BC-BR-434)");
        one.CreatedBy.Should().Be(ApiFactory.UserId);
        list.Items[1].Terms.Should().Be("NET_30", "MM-BR-851 default");
    }
}
