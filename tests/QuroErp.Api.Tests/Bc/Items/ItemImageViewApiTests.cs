using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Application.Bc.Items;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Domain.Bc.Items;

namespace QuroErp.Api.Tests.Bc.Items;

/// <summary>GET /api/bc/items/{itemCd}/image (BC-UC-022): own image, else the item group's in SD-BR-607 order, else 404 (MM-BR-820).</summary>
public class ItemImageViewApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly byte[] CoverJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];
    private static readonly byte[] MemberAJpeg = [0xFF, 0xD8, 0xFF, 0xE1, 4];
    private static readonly byte[] MemberCJpeg = [0xFF, 0xD8, 0xFF, 0xE2, 5];
    private static readonly byte[] OwnJpeg = [0xFF, 0xD8, 0xFF, 0xDB, 6];
    private static readonly byte[] StoredPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 7];

    private static readonly ItemFields Fields = new(
        "HEX BOLT", null, null, "INVENTORY", "EA", "PART", "Y", 1m, 1m, null, null, 0m, null, null, null, null, null, null, true, "TAXABLE");

    private static async Task CreateAsync(HttpClient client, string itemCd)
    {
        using var response = await client.PostAsJsonAsync(
            ItemRoutes.Base, new CreateItemRequest { ItemCd = itemCd, ItemName = "HEX BOLT", ItemClass = "PART" });
        response.EnsureSuccessStatusCode();
    }

    // Plating other than R puts the item in the group of its code without the last letter (MM-BR-808); the API cannot create such an item
    private Task<long> InsertPlatedAsync(string itemCd, string plating) =>
        factory.Items.InsertAsync(Item.Restore(0, itemCd, Fields, plating, 1m, 0, 0), "kim", 1, null!, CancellationToken.None);

    private static async Task UploadAsync(HttpClient client, string itemCd, byte[] image)
    {
        var file = new ByteArrayContent(image);
        file.Headers.ContentType = new MediaTypeHeaderValue(ItemImage.Jpeg);
        using var response = await client.PutAsync(
            ItemRoutes.ImageOf(itemCd), new MultipartFormDataContent { { file, ItemRoutes.ImageFormField, "item.jpg" } });
        response.EnsureSuccessStatusCode();
    }

    [Fact, Trait("Id", "BC-UC-022-T01"), Trait("Id", "BC-UC-022-T06"), Trait("Id", "MM-UT-820")]
    public async Task Get_ItemWithItsOwnImage_ReturnsThatImage_EvenWhenTheGroupHasOne()
    {
        var client = await factory.AdminAsync();
        await CreateAsync(client, "VWA");
        await InsertPlatedAsync("VWAG", "G");
        await UploadAsync(client, "VWA", CoverJpeg);
        await UploadAsync(client, "VWAG", OwnJpeg);

        using var get = await factory.NonAdmin().GetAsync(ItemRoutes.ImageOf("VWAG"));

        get.StatusCode.Should().Be(HttpStatusCode.OK);
        (await get.Content.ReadAsByteArrayAsync()).Should().Equal(OwnJpeg);
    }

    [Fact, Trait("Id", "BC-UC-022-T02"), Trait("Id", "BC-UC-022-T06"), Trait("Id", "MM-UT-820"), Trait("Id", "SD-UT-607")]
    public async Task Get_ItemWithoutImage_ReturnsTheGroupCoverImageFirst_ThenTheNextMemberByCode()
    {
        var client = await factory.AdminAsync();
        await CreateAsync(client, "VWB");
        await InsertPlatedAsync("VWBX", "X");
        await InsertPlatedAsync("VWBC", "C");
        await InsertPlatedAsync("VWBA", "A");
        await UploadAsync(client, "VWBC", MemberCJpeg);
        await UploadAsync(client, "VWBA", MemberAJpeg);
        await UploadAsync(client, "VWB", CoverJpeg);

        using var fromCover = await client.GetAsync(ItemRoutes.ImageOf("VWBX"));
        var coverBytes = await fromCover.Content.ReadAsByteArrayAsync();
        using var clear = await client.DeleteAsync(ItemRoutes.ImageOf("VWB"));
        using var fromMember = await client.GetAsync(ItemRoutes.ImageOf("VWBX"));

        fromCover.StatusCode.Should().Be(HttpStatusCode.OK);
        coverBytes.Should().Equal(CoverJpeg, "the plating R or empty item of the group comes first (SD-BR-607)");
        clear.StatusCode.Should().Be(HttpStatusCode.NoContent);
        fromMember.StatusCode.Should().Be(HttpStatusCode.OK);
        (await fromMember.Content.ReadAsByteArrayAsync()).Should().Equal(MemberAJpeg, "then the other items by item code, not by upload order");
    }

    [Fact, Trait("Id", "BC-UC-022-T03"), Trait("Id", "BC-UC-022-T06"), Trait("Id", "MM-UT-820")]
    public async Task Get_NoItemOrGroupImage_OrUnknownItem_Returns404CommonE006()
    {
        var client = await factory.AdminAsync();
        await CreateAsync(client, "VWC");
        await InsertPlatedAsync("VWCG", "G");

        using var none = await factory.NonAdmin().GetAsync(ItemRoutes.ImageOf("VWCG"));
        using var unknown = await factory.NonAdmin().GetAsync(ItemRoutes.ImageOf("VW-NOPE"));

        foreach (var response in new[] { none, unknown })
        {
            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be(ItemImageService.NotFoundCode);
        }
    }

    [Fact, Trait("Id", "BC-UC-022-T04"), Trait("Id", "BC-UC-022-T06"), Trait("Id", "MM-UT-820"), Trait("Id", "SD-UT-607")]
    public async Task Get_SameRequest_AlwaysReturnsTheSameImage()
    {
        var client = await factory.AdminAsync();
        await CreateAsync(client, "VWD");
        await InsertPlatedAsync("VWDX", "X");
        await InsertPlatedAsync("VWDE", "E");
        await InsertPlatedAsync("VWDB", "B");
        await UploadAsync(client, "VWDE", MemberCJpeg);
        await UploadAsync(client, "VWDB", MemberAJpeg);

        var results = new List<byte[]>();
        for (var i = 0; i < 5; i++)
        {
            using var get = await factory.NonAdmin().GetAsync(ItemRoutes.ImageOf("VWDX"));
            get.StatusCode.Should().Be(HttpStatusCode.OK);
            results.Add(await get.Content.ReadAsByteArrayAsync());
        }

        results.Should().AllSatisfy(r => r.Should().Equal(MemberAJpeg));
    }

    [Fact, Trait("Id", "BC-UC-022-T05"), Trait("Id", "BC-UC-022-T06"), Trait("Id", "MM-UT-820")]
    public async Task Get_ContentTypeMatchesTheStoredFormat_AndTheBytesAreNotResized()
    {
        var client = await factory.AdminAsync();
        await CreateAsync(client, "VWE");
        await CreateAsync(client, "VWF");
        await UploadAsync(client, "VWE", OwnJpeg);
        // Migrated images were never checked on upload, so a PNG can be stored
        factory.Items.Images["VWF"] = StoredPng;

        using var jpeg = await client.GetAsync(ItemRoutes.ImageOf("VWE"));
        using var png = await client.GetAsync(ItemRoutes.ImageOf("VWF"));

        jpeg.Content.Headers.ContentType!.MediaType.Should().Be(ItemImage.Jpeg);
        (await jpeg.Content.ReadAsByteArrayAsync()).Should().Equal(OwnJpeg);
        png.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        (await png.Content.ReadAsByteArrayAsync()).Should().Equal(StoredPng);
    }
}
