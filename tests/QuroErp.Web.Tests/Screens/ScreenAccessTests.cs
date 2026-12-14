using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Tests.Screens;

/// <summary>Screen write access asks the API, as the API screen path policy decides (security.md "화면 쓰기 권한", TASK-CORE-077).</summary>
public class ScreenAccessTests : BunitContext
{
    private readonly FakeScreenAccessApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public ScreenAccessTests()
    {
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(http => http.BaseAddress = new Uri("http://api.test"));
        Services.AddHttpClient<ScreenAccessApiClient>(http => http.BaseAddress = new Uri("http://api.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, ScreenAccess>();
        _auth = AddAuthorization();
    }

    [Theory, Trait("Id", "BC-UT-214"), Trait("Id", "CORE-077-WT-01")]
    [InlineData("manager", true, true, true)]
    [InlineData("user", true, false, false)]
    [InlineData("admin", false, false, false)]
    public async Task CanWrite_IsTheApisFullAccess_WhateverTheRole(string role, bool canRead, bool canWrite, bool expected)
    {
        var access = SignIn(role, new ScreenAccessResponse(canRead, canWrite));

        (await access.CanWriteAsync("/bc/item")).Should().Be(expected);
        _api.Asked.Should().Equal("/bc/item");
    }

    [Fact, Trait("Id", "CORE-077-WT-02")]
    public async Task EachScreenPath_IsAskedOncePerSession()
    {
        var access = SignIn("manager", new ScreenAccessResponse(true, true));

        await access.CanWriteAsync("/bc/item");
        await access.CanWriteAsync("/bc/item");
        await access.CanWriteAsync("/BC/ITEM ");
        await access.CanWriteAsync("/sd/customer");

        _api.Asked.Should().Equal("/bc/item", "/sd/customer");
    }

    [Fact, Trait("Id", "CORE-077-WT-03")]
    public async Task AFailedAnswer_DisablesWriting_AndIsAskedAgain()
    {
        var access = SignIn("manager", new ScreenAccessResponse(true, true));
        _api.Fail = true;

        (await access.CanWriteAsync("/bc/item")).Should().BeFalse();
        _api.Fail = false;
        (await access.CanWriteAsync("/bc/item")).Should().BeTrue();

        _api.Asked.Should().Equal("/bc/item", "/bc/item");
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task CanWrite_SignedOut_IsFalse_AndAScreenPathIsRequired()
    {
        var access = Services.GetRequiredService<IScreenAccess>();

        (await access.CanWriteAsync("/bc/item")).Should().BeFalse();
        _api.Asked.Should().BeEmpty("there is no token to send");
        await access.Invoking(a => a.CanWriteAsync(" ")).Should().ThrowAsync<ArgumentException>();
    }

    [Theory, Trait("Id", "BC-UT-322")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IsSystemAdmin_ReadsTheSessionClaim(bool systemAdmin)
    {
        _auth.SetAuthorized("kim");
        if (systemAdmin)
        {
            _auth.SetClaims(new Claim(WebAuthClaims.SystemAdmin, "true"));
        }

        (await Services.GetRequiredService<IScreenAccess>().IsSystemAdminAsync()).Should().Be(systemAdmin);
    }

    // Screens decide write access through IScreenAccess only, never through roles
    [Fact]
    public void WebSource_HasNoRoleCheck()
    {
        var web = Path.Combine(RepoRoot(), "src", "QuroErp.Web");
        var hits = Directory.EnumerateFiles(web, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".razor", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("IsInRole(", StringComparison.Ordinal) || File.ReadAllText(f).Contains("\"admin\"", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(web, f));

        hits.Should().BeEmpty();
    }

    // Signs in with the role, whose token the screen access API answers with the given access
    private IScreenAccess SignIn(string role, ScreenAccessResponse answer)
    {
        var token = $"token-{role}";
        _api.ByToken[token] = answer;
        var sessionId = Services.GetRequiredService<AccessTokenStore>()
            .Add(new LoginResponse(token, DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        return Services.GetRequiredService<IScreenAccess>();
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuroErp.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("QuroErp.slnx was not found.");
    }
}
