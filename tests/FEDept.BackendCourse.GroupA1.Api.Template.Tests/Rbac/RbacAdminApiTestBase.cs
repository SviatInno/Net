using System.Net.Http.Json;
using System.Text.Json;
using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>
/// A database of its own, bootstrapped RBAC (admin + user roles) and the real application.
/// Requests carry an access cookie issued for the chosen user.
/// </summary>
public abstract class RbacAdminApiTestBase(PostgresFixture postgres) : IAsyncLifetime
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected string ConnectionString { get; private set; } = null!;

    protected ApiFactory Api { get; private set; } = null!;

    protected HttpClient Client { get; private set; } = null!;

    /// <summary>The bootstrap admin: roles <c>admin</c>.</summary>
    protected Guid AdminId { get; private set; }

    /// <summary>An active user with the default <c>user</c> role only.</summary>
    protected Guid UserId { get; private set; }

    /// <summary>Extra configuration for the API of a test class.</summary>
    protected virtual IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>();

    public async Task InitializeAsync()
    {
        ConnectionString = await postgres.CreateDatabaseAsync();
        AdminId = await AddUserAsync(UserStatus.Active);
        UserId = await AddUserAsync(UserStatus.Active);
        var settings = new Dictionary<string, string?>(Settings)
        {
            [RbacOptions.BootstrapAdminUserIdKey] = AdminId.ToString(),
        };
        Api = new ApiFactory(ConnectionString, settings);
        Client = Api.CreateCookielessClient();
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await Api.DisposeAsync();
    }

    protected AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);

    protected async Task<Guid> AddUserAsync(UserStatus status)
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

    protected async Task<long> VersionAsync()
    {
        await using var db = NewDb();
        return (await db.RbacPolicyState.AsNoTracking().SingleAsync()).Version;
    }

    protected async Task<Guid> RoleIdAsync(string name)
    {
        await using var db = NewDb();
        return await db.Roles.Where(r => r.Name == name).Select(r => r.Id).SingleAsync();
    }

    protected async Task<Guid> PermissionIdAsync(string name)
    {
        await using var db = NewDb();
        return await db.Permissions.Where(p => p.Name == name).Select(p => p.Id).SingleAsync();
    }

    /// <summary>Sends a request as <paramref name="actor"/> (the admin by default); <c>null</c> sends no cookie.</summary>
    protected Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null, Guid? actor = default, bool anonymous = false) =>
        SendContentAsync(method, path, body is null ? null : JsonContent.Create(body), actor, anonymous);

    /// <summary>Like <see cref="SendAsync"/> with any body: raw JSON, multipart.</summary>
    protected Task<HttpResponseMessage> SendContentAsync(HttpMethod method, string path, HttpContent? content, Guid? actor = default, bool anonymous = false)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        if (!anonymous)
        {
            var token = Api.Services.GetRequiredService<TokenService>().IssuePair(actor ?? AdminId).AccessToken;
            request.Headers.Add("Cookie", $"{AuthCookies.AccessCookie}={token}");
        }

        return Client.SendAsync(request);
    }

    protected Task<HttpResponseMessage> GetAsync(string path, Guid? actor = default) => SendAsync(HttpMethod.Get, path, actor: actor);

    protected Task<HttpResponseMessage> PostAsync(string path, object body, Guid? actor = default) => SendAsync(HttpMethod.Post, path, body, actor);

    protected Task<HttpResponseMessage> PutAsync(string path, object body, Guid? actor = default) => SendAsync(HttpMethod.Put, path, body, actor);

    protected Task<HttpResponseMessage> DeleteAsync(string path, Guid? actor = default) => SendAsync(HttpMethod.Delete, path, actor: actor);

    protected static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(Json))!;

    protected static async Task<ProblemBody> ProblemAsync(HttpResponseMessage response) =>
        await ReadAsync<ProblemBody>(response);

    protected async Task<AccessDecision> AuthorizeAsync(Guid userId, string permission, string action)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccessControl>()
            .AuthorizeAsync(userId, permission, action, CancellationToken.None);
    }

    protected async Task<RoleBody> CreateRoleAsync(string name)
    {
        using var response = await PostAsync("/admin/rbac/roles", new { name });
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<RoleBody>(response);
    }

    protected async Task<PermissionBody> CreatePermissionAsync(string name, params string[] actions)
    {
        using var response = await PostAsync("/admin/rbac/permissions", new { name, actions });
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<PermissionBody>(response);
    }

    protected async Task<GrantBody> CreateGrantAsync(Guid roleId, Guid permissionId, params string[] actions)
    {
        using var response = await PostAsync("/admin/rbac/grants", new { roleId, permissionId, actions });
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<GrantBody>(response);
    }

    public sealed record ProblemBody(int Status, string Code, Dictionary<string, string[]>? Errors);

    public sealed record RoleBody(Guid Id, string Name, string? Description, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

    public sealed record PermissionBody(Guid Id, string Name, string? Description, string[] Actions, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

    public sealed record GrantBody(Guid Id, Guid RoleId, Guid PermissionId, bool AllActions, string[] Actions, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

    public sealed record UserRolesBody(Guid UserId, Guid[] RoleIds);
}
