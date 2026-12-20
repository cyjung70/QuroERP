using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using QuroErp.Api.Common;
using QuroErp.Api.Common.Auth;
using QuroErp.Api.Common.Errors;
using QuroErp.Api.Common.McpLogs;
using QuroErp.Api.Common.OpenApi;
using QuroErp.Api.Mcp;
using QuroErp.Application;
using QuroErp.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddQuroAuthentication(builder.Configuration);
// MCP endpoint /mcp over the REST API (mcp-server.md)
builder.Services.AddQuroMcp(builder.Configuration);
// The tool call log (sys_mcp_call_log, BC-BR-697) the MCP call filter writes through
builder.Services.AddScoped<IMcpCallLogWriter, McpCallLogWriter>();

builder.Services.AddControllers();
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ForbiddenProblem.AddCode);
builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddOpenApi(o => o.AddDocumentTransformer<BearerSecuritySchemeTransformer>());

// Web 서버가 보낸 X-Forwarded-For로 사용자 IP를 남긴다. 기본은 loopback 프록시만 믿는다 [확인 필요: 배포 때 KnownProxies]
builder.Services.Configure<ForwardedHeadersOptions>(o => o.ForwardedHeaders = ForwardedHeaders.XForwardedFor);

var app = builder.Build();

app.UseForwardedHeaders();

// DomainException → 422, NotFoundException → 404 with ProblemDetails code/args
app.UseExceptionHandler();
// Development only. /openapi/v1.json keeps the sign-in every endpoint needs. Swagger UI (/swagger) and the copy of the
// document it reads open without sign-in for local API checks; the API calls still need the token from POST /api/auth/login
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapOpenApi(SwaggerDocument).AllowAnonymous();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/swagger/v1/swagger.json", "QuroERP API"));
}

// Outside Development only: locally the API also answers on http, so Swagger UI opened on http can read its document
// without being sent to the https port (a cross-origin redirect the browser rejects as "Failed to fetch")
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

// 401·403 등 본문 없는 오류를 ProblemDetails로 돌려준다 (api.md "오류")
app.UseStatusCodePages();

// Request language (Accept-Language) for translated names: ko (default), en (i18n.md)
app.UseRequestLocalization(o =>
{
    o.SetDefaultCulture("ko").AddSupportedCultures("ko", "en").AddSupportedUICultures("ko", "en");
    o.RequestCultureProviders = [new AcceptLanguageHeaderRequestCultureProvider()];
});

app.UseAuthentication();
// edition, license_state and client_type on every request log (BC-BR-019)
app.UseMiddleware<UsageLogScopeMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();

// /mcp: same sign-in as the REST API, client_type AI, per-minute limit (BC-BR-694, BC-BR-696). Mcp:Enabled false: 404
app.MapQuroMcp();

// Container health (reports.md "배포"): database and Chromium, no sign-in
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();

/// <summary>통합 테스트(WebApplicationFactory)에서 쓴다.</summary>
public partial class Program
{
    /// <summary>Route of the OpenAPI document Swagger UI reads, without sign-in (Development only).</summary>
    public const string SwaggerDocument = "/swagger/{documentName}/swagger.json";
}
