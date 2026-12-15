using System.Net;
using System.Net.Http.Json;
using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>RBAC in the HTTP pipeline: 401 before RBAC, 403/503 before the handler, deny by default (task A4).</summary>
[Collection(PostgresCollection.Name)]
public sealed class RbacAuthorizationTests(PostgresFixture postgres) : IAsyncLifetime
{
    private string _connectionString = null!;
    private RbacTestHost _host = null!;
    private Guid _reader;
    private Guid _noRoles;
    private Guid _readerRoleId;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateDatabaseAsync();
        _reader = await AddUserAsync(UserStatus.Active);
        _noRoles = await AddUserAsync(UserStatus.Active);

        // docs@read and docs@write exist; role "reader" has docs@read and is assigned to _reader.
        var docs = new Permission { Id = Guid.NewGuid(), Name = "docs", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        docs.Actions.AddRange([
            new PermissionAction { PermissionId = docs.Id, Action = "read" },
            new PermissionAction { PermissionId = docs.Id, Action = "write" },
        ]);
        var reader = new Role { Id = Guid.NewGuid(), Name = "reader", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        _readerRoleId = reader.Id;
        var grant = new RoleGrant
        {
            Id = Guid.NewGuid(), RoleId = reader.Id, PermissionId = docs.Id, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        grant.Actions.Add(new RoleGrantAction { GrantId = grant.Id, PermissionId = docs.Id, Action = "read" });
        await ChangeAsync(db =>
        {
            db.AddRange(docs, reader, grant, new UserRole { UserId = _reader, RoleId = reader.Id });
            return Task.CompletedTask;
        });

        _host = await RbacTestHost.StartAsync(_connectionString);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_connectionString).Options);

    private async Task ChangeAsync(Func<AppDbContext, Task> change)
    {
        await using var db = NewDb();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await change(db);
        await db.SaveChangesAsync();
        await db.RbacPolicyState.ExecuteUpdateAsync(s => s.SetProperty(x => x.Version, x => x.Version + 1));
        await transaction.CommitAsync();
    }

    private async Task<Guid> AddUserAsync(UserStatus status)
    {
        var id = Guid.NewGuid();
        await using var db = NewDb();
        db.Users.Add(new User
        {
            Id = id,
            Email = TestData.NewEmail(),
            PasswordHash = "not-a-real-hash",
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private sealed record Problem(int Status, string Code);

    private static async Task<string> WithoutTraceIdAsync(HttpResponseMessage response)
    {
        var problem = (await response.Content.ReadFromJsonAsync<Dictionary<string, object?>>())!;
        problem.Remove("traceId");
        return string.Join(";", problem.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}"));
    }

    private static async Task<Problem> ProblemAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Problem>())!;

    [Fact]
    public async Task Allowed_RunsTheHandler()
    {
        using var response = await _host.GetAsync("/test/docs/42", _reader);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("\"42\"", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, _host.HandlerCalls);
    }

    [Fact]
    public async Task WithoutSession_Returns401_BeforeRbac()
    {
        using var response = await _host.GetAsync("/test/docs/42", userId: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_session", (await ProblemAsync(response)).Code);
        Assert.Equal(0, _host.HandlerCalls);
        Assert.DoesNotContain(_host.Logs.Entries, e => e.Contains("Access denied") || e.Contains("Access check"));
    }

    [Theory]
    [InlineData(UserStatus.Blocked)]
    [InlineData(UserStatus.Pending)]
    [InlineData(UserStatus.Deleting)]
    public async Task InactiveUserWithValidToken_Returns401_Not403(UserStatus status)
    {
        var userId = await AddUserAsync(status);

        using var response = await _host.GetAsync("/test/docs/42", userId);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, _host.HandlerCalls);
    }

    [Fact]
    public async Task Denied_Returns403_WithoutDetails_AndDoesNotRunTheHandler()
    {
        using var response = await _host.GetAsync("/test/docs/42", _noRoles);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal("forbidden", (await ProblemAsync(response)).Code);
        Assert.DoesNotContain("docs", body);
        Assert.DoesNotContain("permission", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("reader", body);
        Assert.Equal(0, _host.HandlerCalls);
        Assert.Contains(_host.Logs.Entries, e =>
            e.Contains("Access denied") && e.Contains(_noRoles.ToString()) && e.Contains("docs") && e.Contains("read") && e.Contains("ReadDoc"));
    }

    [Fact]
    public async Task Denied_LooksTheSameForAnyResourceId()
    {
        using var first = await _host.GetAsync("/test/docs/existing", _noRoles);
        using var second = await _host.GetAsync("/test/docs/missing", _noRoles);

        Assert.Equal(HttpStatusCode.Forbidden, first.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, second.StatusCode);
        Assert.Equal(await WithoutTraceIdAsync(first), await WithoutTraceIdAsync(second));
        Assert.Equal(0, _host.HandlerCalls);
    }

    [Fact]
    public async Task PolicyChange_AppliesWithTheSameToken()
    {
        using (var before = await _host.GetAsync("/test/docs/1", _noRoles))
        {
            Assert.Equal(HttpStatusCode.Forbidden, before.StatusCode);
        }

        await ChangeAsync(db =>
        {
            db.UserRoles.Add(new UserRole { UserId = _noRoles, RoleId = _readerRoleId });
            return Task.CompletedTask;
        });

        using var after = await _host.GetAsync("/test/docs/1", _noRoles);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task UnavailablePolicy_Returns503_AndDoesNotRunTheHandler()
    {
        // Committed but inconsistent: an all-actions grant that still lists actions.
        await ChangeAsync(async db => await db.RoleGrants.ExecuteUpdateAsync(g => g.SetProperty(x => x.AllActions, true)));

        using var response = await _host.GetAsync("/test/docs/42", _reader);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("service_unavailable", (await ProblemAsync(response)).Code);
        Assert.Equal(0, _host.HandlerCalls);
        Assert.Contains(_host.Logs.Entries, e => e.Contains("Access check unavailable") && e.Contains("ReadDoc"));
    }

    [Fact]
    public async Task UnmarkedEndpoint_IsDeniedByDefault()
    {
        using var anonymous = await _host.GetAsync("/test/unmarked", userId: null);
        using var authenticated = await _host.GetAsync("/test/unmarked", _reader);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, authenticated.StatusCode);
        Assert.Equal(0, _host.HandlerCalls);
        Assert.Contains(_host.Logs.Entries, e => e.Contains("declares no permission") && e.Contains("/test/unmarked"));
    }

    [Fact]
    public async Task ExplicitlyPublicAndSessionOnlyEndpoints_DoNotUseRbac()
    {
        using var publicResponse = await _host.GetAsync("/test/public", userId: null);
        using var sessionResponse = await _host.GetAsync("/test/session", _noRoles);
        using var sessionAnonymous = await _host.GetAsync("/test/session", userId: null);

        Assert.Equal(HttpStatusCode.OK, publicResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, sessionResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, sessionAnonymous.StatusCode);
    }

    [Fact]
    public async Task UnknownRouteAndMethod_AreLeftToRouting()
    {
        using var unknown = await _host.GetAsync("/test/nothing-here", userId: null);
        using var wrongMethod = await _host.Client.PostAsync("/test/docs/1", null);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethod.StatusCode);
    }
}

/// <summary>Permission and action names on endpoints are validated when the endpoint is mapped.</summary>
public sealed class RequirePermissionTests
{
    [Theory]
    [InlineData("Docs", "read")]
    [InlineData("docs", "Read")]
    [InlineData("", "read")]
    [InlineData("docs", "read any")]
    public void RequirePermission_RejectsNamesThatAreNotNormalized(string permission, string action)
    {
        var app = WebApplication.CreateBuilder().Build();

        Assert.Throws<ArgumentException>(() => app.MapGet("/x", () => "x").RequirePermission(permission, action));
    }
}

/// <summary>Every endpoint of the real application states its access explicitly (task A4).</summary>
[Collection(PostgresCollection.Name)]
public sealed class EndpointAccessInventoryTests(PostgresFixture postgres)
{
    [Fact]
    public void EveryEndpoint_IsPublic_SessionOnly_OrDeclaresAPermission()
    {
        using var api = ApiFactory.Create(postgres, confirmation: false);
        var endpoints = api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        Assert.NotEmpty(endpoints);

        var sessionOnly = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var name = endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ?? endpoint.RoutePattern.RawText!;
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            {
                continue;
            }

            var authorize = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.True(authorize.Count > 0, $"Endpoint {name} is neither public nor protected explicitly.");
            if (endpoint.Metadata.GetMetadata<RequiredPermission>() is null)
            {
                sessionOnly.Add(name);
            }
        }

        // Session-only endpoints belong to authentication; every other protected one goes through RBAC.
        Assert.Equal(["GetCurrentUser"], sessionOnly);
    }

    [Fact]
    public async Task HealthEndpoints_ArePublic()
    {
        await using var api = ApiFactory.Create(postgres, confirmation: false);
        using var client = api.CreateApiClient();

        using var health = await client.GetAsync("/health");
        using var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }
}
