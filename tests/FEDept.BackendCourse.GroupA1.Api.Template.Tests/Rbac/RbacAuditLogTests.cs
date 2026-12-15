using System.Net;
using System.Net.Http.Json;
using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>
/// RBAC audit log (task A11): the required events are written, and nothing secret is, even with every
/// category captured at Trace level. Uses a real registration and password login, so the cookies in
/// requests are the ones the API issued.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class RbacAuditLogTests(PostgresFixture postgres)
{
    private const string Description = "confidential-role-description-7f3a";

    [Fact]
    public async Task AdminSession_LogsEvents_WithoutSecrets()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var settings = new Dictionary<string, string?> { ["LOGIN_EMAIL_CONFIRMATION_ENABLED"] = "false" };

        // The first user registers before RBAC exists; the restart bootstraps them as admin.
        var adminEmail = TestData.NewEmail("admin");
        var userEmail = TestData.NewEmail("user");
        await using (var first = new ApiFactory(connectionString, settings))
        {
            using var client = first.CreateApiClient();
            using var registered = await client.RegisterAsync(adminEmail);
            Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        }

        Guid adminId;
        string passwordHash;
        await using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options))
        {
            var admin = await db.Users.SingleAsync(u => u.Email == adminEmail);
            (adminId, passwordHash) = (admin.Id, admin.PasswordHash);
        }

        settings[RbacOptions.BootstrapAdminUserIdKey] = adminId.ToString();
        await using var api = new ApiFactory(connectionString, settings);
        using var anonymous = api.CreateCookielessClient();
        using (var registered = await anonymous.RegisterAsync(userEmail))
        {
            Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        }

        var adminCookies = await anonymous.LoginDirectAsync(adminEmail);
        var userCookies = await anonymous.LoginDirectAsync(userEmail);

        // Admin: a change, a rejected change; user: a denied call.
        using var created = await SendAsync(anonymous, HttpMethod.Post, "/admin/rbac/roles", adminCookies.AccessToken,
            new { name = "auditors", description = Description });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var roleId = (await created.Content.ReadFromJsonAsync<RbacAdminApiTestBase.RoleBody>(RbacAdminApiTestBase.Json))!.Id;
        using var rejected = await SendAsync(anonymous, HttpMethod.Put, $"/admin/rbac/users/{adminId}/roles", adminCookies.AccessToken,
            new { roleIds = Array.Empty<Guid>() });
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        using var denied = await SendAsync(anonymous, HttpMethod.Get, "/admin/rbac/roles", userCookies.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var logs = api.Logs.Entries.ToList();

        // Required events.
        Assert.Contains(logs, e => e.Contains("RBAC bootstrap completed") && e.Contains(adminId.ToString()));
        Assert.Contains(logs, e => e.Contains("RBAC policy snapshot loaded"));
        Assert.Contains(logs, e => e.Contains("RBAC changed") && e.Contains("CreateRole") && e.Contains("role") && e.Contains(roleId.ToString())
            && e.Contains(adminId.ToString()) && e.Contains("policy version"));
        Assert.Contains(logs, e => e.Contains("RBAC admin operation rejected") && e.Contains("ReplaceUserRoles") && e.Contains("409") && e.Contains("last_rbac_manager"));
        Assert.Contains(logs, e => e.Contains("Access denied") && e.Contains("rbac") && e.Contains("manage") && e.Contains("ListRoles"));

        // Forbidden content.
        string[] secrets =
        [
            Description,
            TestData.Password,
            passwordHash,
            adminCookies.AccessToken,
            adminCookies.Refresh.Value.ToString(),
            userCookies.AccessToken,
            userCookies.Refresh.Value.ToString(),
            ApiFactory.JwtAccessSecret,
            ApiFactory.JwtRefreshSecret,
            ApiFactory.LoginChallengeHmacKey,
            ApiFactory.AuditHmacKey,
            ApiFactory.HmacKey,
        ];
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(logs, e => e.Contains(secret, StringComparison.Ordinal));
        }

        Assert.DoesNotContain(logs, e => e.Contains("access_token=", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(logs, e => e.Contains("Set-Cookie", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(logs, e => e.Contains("\"name\":\"auditors\"", StringComparison.Ordinal));
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, string accessToken, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", $"access_token={accessToken}");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(request);
    }
}
