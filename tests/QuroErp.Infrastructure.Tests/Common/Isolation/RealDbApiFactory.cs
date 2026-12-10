using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using QuroErp.Infrastructure;

namespace QuroErp.Infrastructure.Tests.Common.Isolation;

/// <summary>
/// The API on a migrated test schema with its real repositories (TASK-CORE-102). The API tests run on fakes; this host lets a test
/// sign in to two companies of one database and call every finished endpoint as each of them.
/// </summary>
public sealed class RealDbApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connectionString);
        builder.UseSetting("Jwt:SigningKey", "isolation-test-signing-key-0123456789-abcdefghij");
        builder.UseSetting("Auth:RateLimit:PerMinute", "1000");
    }
}
