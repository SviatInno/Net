using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Security;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>
/// A host with the application's real authentication and RBAC registrations (same extension methods
/// and middleware order as <c>Program</c>) plus test endpoints, because the application itself has
/// no RBAC-protected endpoint yet. Each handler counts its calls, so tests can prove it never ran.
/// </summary>
public sealed class RbacTestHost : IAsyncDisposable
{
    private readonly WebApplication _app;
    private int _handlerCalls;

    private RbacTestHost(WebApplication app, CapturingLoggerProvider logs)
    {
        _app = app;
        Logs = logs;
    }

    /// <summary>Available once the host is started.</summary>
    public HttpClient Client { get; private set; } = null!;

    public CapturingLoggerProvider Logs { get; }

    public IServiceProvider Services => _app.Services;

    public int HandlerCalls => Volatile.Read(ref _handlerCalls);

    public static async Task<RbacTestHost> StartAsync(string connectionString)
    {
        var logs = new CapturingLoggerProvider();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JWT_ACCESS_SECRET"] = ApiFactory.JwtAccessSecret,
            ["JWT_REFRESH_SECRET"] = ApiFactory.JwtRefreshSecret,
            ["LOGIN_CHALLENGE_HMAC_KEY"] = ApiFactory.LoginChallengeHmacKey,
            ["AUDIT_LOG_HMAC_KEY"] = ApiFactory.AuditHmacKey,
            ["JWT_ISSUER"] = ApiFactory.JwtIssuer,
            ["JWT_AUDIENCE"] = ApiFactory.JwtAudience,
            ["LOGIN_MAGIC_LINK_URL"] = "http://localhost:5173/login/confirm",
        });
        builder.Logging.ClearProviders().AddProvider(logs).SetMinimumLevel(LogLevel.Trace);

        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<DatabaseUnavailableExceptionHandler>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddApiRateLimiting();
        builder.Services.AddFrontendSecurity();
        builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));
        builder.Services.AddAuthenticationFeature(builder.Configuration);
        builder.Services.AddRbac();

        var app = builder.Build();
        var host = new RbacTestHost(app, logs);

        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseFrontendSecurity();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapGet("/test/docs/{id}", (string id) => host.Handled(id))
            .RequirePermission("docs", "read")
            .WithName("ReadDoc");
        app.MapGet("/test/unmarked", () => host.Handled("unmarked"));
        app.MapGet("/test/public", () => host.Handled("public")).AllowAnonymous();
        app.MapGet("/test/session", () => host.Handled("session")).RequireAuthorization();

        await app.StartAsync();
        host.Client = app.GetTestClient();
        host.Client.BaseAddress = new Uri("https://localhost");
        return host;
    }

    /// <summary>A GET with the <c>access_token</c> cookie of a fresh access token for <paramref name="userId"/>.</summary>
    public Task<HttpResponseMessage> GetAsync(string path, Guid? userId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (userId is { } id)
        {
            var token = Services.GetRequiredService<TokenService>().IssuePair(id).AccessToken;
            request.Headers.Add("Cookie", $"{AuthCookies.AccessCookie}={token}");
        }

        return Client.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private IResult Handled(string value)
    {
        Interlocked.Increment(ref _handlerCalls);
        return Results.Ok(value);
    }
}
