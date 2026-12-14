using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using QuroErp.Contracts.Bc.Items;

namespace QuroErp.Api.Tests.Bc.Items;

/// <summary>/api/bc/items/uploads (BC-UC-025): check and save need Full Access on the item master screen (MM-BR-829).</summary>
public class ItemUploadApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Heading = "ItemCd,ItemName,ItemType,Unit,ItemClass,UsdPrc,UpcCode";

    private static readonly string ValidateUrl = $"{ItemUploadRoutes.Base}/{ItemUploadRoutes.Validate}";

    private static MultipartFormDataContent Form(string text) => Form(Encoding.UTF8.GetBytes(text));

    private static MultipartFormDataContent Form(byte[] content)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return new MultipartFormDataContent { { file, ItemUploadRoutes.FormField, "items.csv" } };
    }

    private static string Csv(params string[] rows) => string.Join("\r\n", [Heading, .. rows]) + "\r\n";

    private static async Task<string?> CodeOf(HttpResponseMessage response) => (await response.ReadProblemAsync()).GetProperty("code").GetString();

    private static async Task<ItemListDto> ListAsync(HttpClient client, string prefix) =>
        (await client.GetFromJsonAsync<ItemListDto>($"{ItemRoutes.Base}?itemCd={prefix}&size=500"))!;

    [Fact, Trait("Id", "MM-UT-826")]
    public async Task Template_IsTheHeadingOnlyUtf8Csv()
    {
        using var response = await factory.NonAdmin().GetAsync($"{ItemUploadRoutes.Base}/{ItemUploadRoutes.Template}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var text = await response.Content.ReadAsStringAsync();
        text.Should().StartWith("ItemCd,ItemName,ItemType,Unit,ItemClass,");
        text.TrimEnd().Should().NotContain("\n");
    }

    [Fact, Trait("Id", "BC-UC-025-T01"), Trait("Id", "MM-UT-826")]
    public async Task MissingOrUnknownColumn_OversizeOrNoFile_Return400MmE826_AndNoRowIsChecked()
    {
        var client = await factory.AdminAsync();
        var oversize = Encoding.UTF8.GetBytes(Csv("UPT1A,BOLT,,,PART,,")).Concat(new byte[ItemUploadRoutes.MaxBytes]).ToArray();

        using var missing = await client.PostAsync(ValidateUrl, Form("ItemCd,ItemName,ItemType,Unit\r\nUPT1B,BOLT,,\r\n"));
        using var unknown = await client.PostAsync(ValidateUrl, Form("ItemCd,ItemName,ItemType,Unit,ItemClass,MvgCost\r\nUPT1C,BOLT,,,PART,1\r\n"));
        using var large = await client.PostAsync(ValidateUrl, Form(oversize));
        using var largeSave = await client.PostAsync(ItemUploadRoutes.Base, Form(oversize));
        using var noFile = await client.PostAsync(ValidateUrl, new MultipartFormDataContent { { new StringContent("x"), "other" } });

        var firstArgs = new List<string?>();
        foreach (var response in new[] { missing, unknown, large, largeSave, noFile })
        {
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var problem = await response.ReadProblemAsync();
            problem.GetProperty("code").GetString().Should().Be("MM-E-826");
            firstArgs.Add(problem.GetProperty("args")[0].ToString());
        }
        firstArgs.Should().Equal("ItemClass", "MvgCost", "2097152", "2097152", ItemUploadRoutes.FormField);
        (await ListAsync(client, "UPT1")).Items.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-025-T02"), Trait("Id", "MM-UT-828")]
    public async Task OneErrorRow_ValidateListsIt_SaveReturns400MmE828_AndSavesNothing()
    {
        var client = await factory.AdminAsync();
        var csv = Csv("UPT2A,BOLT,,,PART,,", "UPT2B,NUT,,BOX,PART,,", "UPT2C,WASHER,,,PART,,");

        var check = await (await client.PostAsync(ValidateUrl, Form(csv))).Content.ReadFromJsonAsync<ItemUploadCheckDto>();
        using var save = await client.PostAsync(ItemUploadRoutes.Base, Form(csv));

        check!.RowCount.Should().Be(3);
        check.Code.Should().Be("MM-E-828");
        check.Errors.Should().Equal(new ItemUploadErrorDto(2, "Unit", "BOX", "Common-E-002"));
        save.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await save.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("MM-E-828");
        problem.GetProperty("args")[0].GetInt32().Should().Be(1);
        var error = problem.GetProperty("errors")[0];
        (error.GetProperty("row").GetInt32(), error.GetProperty("column").GetString(), error.GetProperty("reason").GetString())
            .Should().Be((2, "Unit", "Common-E-002"));
        (await ListAsync(client, "UPT2")).Items.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-025-T03"), Trait("Id", "MM-UT-827")]
    public async Task ExistingItemOrBarcode_AndRowsRepeatedInTheFile_AreErrors()
    {
        var client = await factory.AdminAsync();
        (await client.PostAsJsonAsync(ItemRoutes.Base, new CreateItemRequest
        {
            ItemCd = "UPT3A",
            ItemName = "BOLT",
            ItemClass = "PART",
            UpcCode = "8800000301",
        })).EnsureSuccessStatusCode();
        var csv = Csv(
            "UPT3A,BOLT,,,PART,,",
            "UPT3B,NUT,,,PART,,8800000301",
            "UPT3C,WASHER,,,PART,,8800000302",
            "UPT3C,WASHER 2,,,PART,,",
            "UPT3D,PIN,,,PART,,8800000302",
            "UPT3E,CLIP,,,PART,,");

        var check = await (await client.PostAsync(ValidateUrl, Form(csv))).Content.ReadFromJsonAsync<ItemUploadCheckDto>();

        check!.RowCount.Should().Be(6);
        check.Errors.Should().Equal(
            new ItemUploadErrorDto(1, "ItemCd", "UPT3A", "MM-E-801"),
            new ItemUploadErrorDto(2, "UpcCode", "8800000301", "MM-E-817"),
            new ItemUploadErrorDto(4, "ItemCd", "UPT3C", "MM-E-801"),
            new ItemUploadErrorDto(5, "UpcCode", "8800000302", "MM-E-817"));
        (await ListAsync(client, "UPT3")).Items.Select(i => i.ItemCd).Should().Equal("UPT3A");
    }

    [Fact, Trait("Id", "BC-UC-025-T04"), Trait("Id", "MM-UT-828"), Trait("Id", "MM-UT-827")]
    public async Task ValidFile_ValidateSavesNothing_SaveRegistersEveryRow_AsTheMasterReadsThem()
    {
        var client = await factory.AdminAsync();
        var csv = "itemclass,ITEMCD,ItemName,ItemType,Unit,UsdPrc,LotManaged,Memo1\r\n"
            + "PART,UPT4A,BOLT,,,2.5,true,\"M8, zinc\"\r\n\r\n"
            + "PART,UPT4B,NUT KIT,KIT,PCS,,,\r\n";

        var check = await (await client.PostAsync(ValidateUrl, Form(csv))).Content.ReadFromJsonAsync<ItemUploadCheckDto>();
        var beforeSave = await ListAsync(client, "UPT4");
        using var save = await client.PostAsync(ItemUploadRoutes.Base, Form(csv));

        (check!.RowCount, check.Code).Should().Be((2, (string?)null));
        check.Errors.Should().BeEmpty();
        beforeSave.Items.Should().BeEmpty();
        save.StatusCode.Should().Be(HttpStatusCode.OK);
        (await save.Content.ReadFromJsonAsync<ItemUploadResultDto>())!.CreatedCount.Should().Be(2);
        var items = (await ListAsync(factory.NonAdmin(), "UPT4")).Items;
        items.Should().HaveCount(2);
        items.Single(i => i.ItemCd == "UPT4A").Should().BeEquivalentTo(new
        {
            ItemName = "BOLT",
            ItemType = "INVENTORY",
            Unit = "EA",
            ValidFlag = "Y",
            UsdPrc = 2.5m,
            MvgCost = 2.5m,
            OnhandQty = 0m,
            LotManaged = true,
            Memo1 = "M8, zinc",
        });
        items.Single(i => i.ItemCd == "UPT4B").Should().BeEquivalentTo(new { ItemType = "KIT", Unit = "PCS", UsdPrc = 0.01m, LotManaged = false });
        items.Single(i => i.ItemCd == "UPT4A").LotManagedFrom.Should().NotBeNull();

        using var again = await client.PostAsync(ItemUploadRoutes.Base, Form(csv));
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CodeOf(again)).Should().Be("MM-E-828");
    }

    [Fact, Trait("Id", "BC-UC-025-T05"), Trait("Id", "MM-UT-829")]
    public async Task WithoutFullAccess_ValidateAndSaveReturn403()
    {
        var reader = factory.NonAdmin();
        var csv = Csv("UPT5A,BOLT,,,PART,,");

        using var validate = await reader.PostAsync(ValidateUrl, Form(csv));
        using var save = await reader.PostAsync(ItemUploadRoutes.Base, Form(csv));

        validate.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        save.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ListAsync(await factory.AdminAsync(), "UPT5")).Items.Should().BeEmpty();
    }
}
