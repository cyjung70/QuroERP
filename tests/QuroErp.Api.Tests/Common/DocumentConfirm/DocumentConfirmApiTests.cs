using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Application.Bc.Roles;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Contracts.Mm.SupplierInvoices;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Common.DocumentConfirm;

/// <summary>
/// Confirm and bulk confirm of the four documents need Full Access on the document's screen (TASK-CORE-113, BC-BR-609). The
/// confirmation itself is covered by the service tests on real PostgreSQL; these check that the screen guards both routes before
/// anything is read.
/// </summary>
public class DocumentConfirmApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateTimeOffset Version = new(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);

    public static TheoryData<string, string> Documents => new()
    {
        { SalesOrderRoutes.Base, ScreenPaths.SalesOrder },
        { ShipmentRoutes.Base, ScreenPaths.Shipment },
        { GoodsReceiptRoutes.Base, ScreenPaths.GoodsReceipt },
        { SupplierInvoiceRoutes.Base, ScreenPaths.SupplierInvoice },
    };

    [Theory, Trait("Id", "BC-UT-609"), Trait("Rule", "BC-BR-609")]
    [MemberData(nameof(Documents))]
    public async Task Confirm_WithReadAccessOnly_Is403CommonE007(string route, string screenPath)
    {
        await using var readOnly = new ApiFactory();
        readOnly.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(screenPath, false)));
        var client = readOnly.NonAdmin();

        using var one = await client.PostAsJsonAsync($"{route}/1/{DocumentConfirmRoutes.Confirm}", new { version = Version });
        using var many = await client.PostAsJsonAsync(
            $"{route}/{DocumentConfirmRoutes.Confirm}", new ConfirmDocumentsRequest([new(1, Version)]));

        one.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await one.ReadProblemAsync()).GetProperty("code").GetString().Should().Be(ProblemCodes.Forbidden);
        many.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await many.ReadProblemAsync()).GetProperty("code").GetString().Should().Be(ProblemCodes.Forbidden);
    }

    [Theory, Trait("Id", "BC-UT-609"), Trait("Rule", "BC-BR-609")]
    [MemberData(nameof(Documents))]
    public async Task Unconfirm_WithReadAccessOnly_Is403CommonE007_AndWithoutSignIn_401(string route, string screenPath)
    {
        await using var readOnly = new ApiFactory();
        readOnly.Roles.ExtraGrants.Add(("manager", new RoleMenuGrant(screenPath, false)));

        using var forbidden = await readOnly.NonAdmin().PostAsJsonAsync(
            $"{route}/1/{DocumentConfirmRoutes.Unconfirm}", new UnconfirmDocumentRequest(Version));
        using var anonymous = await factory.CreateClient().PostAsJsonAsync(
            $"{route}/1/{DocumentConfirmRoutes.Unconfirm}", new UnconfirmDocumentRequest(Version));

        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await forbidden.ReadProblemAsync()).GetProperty("code").GetString().Should().Be(ProblemCodes.Forbidden);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory, Trait("Id", "BC-UT-609"), Trait("Rule", "BC-BR-609")]
    [InlineData(SalesOrderRoutes.Base)]
    [InlineData(ShipmentRoutes.Base)]
    [InlineData(GoodsReceiptRoutes.Base)]
    [InlineData(SupplierInvoiceRoutes.Base)]
    public async Task Confirm_WithoutTheScreen_Is403_AndWithoutSignIn_401(string route)
    {
        using var forbidden = await factory.NonAdmin().PostAsJsonAsync(
            $"{route}/{DocumentConfirmRoutes.Confirm}", new ConfirmDocumentsRequest([new(1, Version)]));
        using var anonymous = await factory.CreateClient().PostAsJsonAsync($"{route}/1/{DocumentConfirmRoutes.Confirm}", new { version = Version });

        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
