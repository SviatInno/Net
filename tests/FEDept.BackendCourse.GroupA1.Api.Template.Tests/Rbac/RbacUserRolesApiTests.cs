using System.Net;
using System.Text.Json;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>/admin/rbac/users/{userId}/roles (A9), the last-manager rule (A10) and access to the admin API.</summary>
[Collection(PostgresCollection.Name)]
public sealed class RbacUserRolesApiTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    [Fact]
    public async Task Get_ReturnsRoleIdsOnly()
    {
        using var response = await GetAsync($"/admin/rbac/users/{UserId}/roles");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<UserRolesBody>(response);
        Assert.Equal(UserId, body.UserId);
        Assert.Equal([await RoleIdAsync("user")], body.RoleIds);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(["userId", "roleIds"], document.RootElement.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task Get_Errors()
    {
        using var malformed = await GetAsync("/admin/rbac/users/not-an-id/roles");
        using var missing = await GetAsync($"/admin/rbac/users/{Guid.NewGuid()}/roles");

        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains(Api.Logs.Entries, e => e.Contains("GetUserRoles") && e.Contains("404"));
    }

    [Fact]
    public async Task Replace_SetsExactlyTheGivenRoles_AndAppliesWithTheSameToken()
    {
        var editor = await CreateRoleAsync("editor");
        var userRole = await RoleIdAsync("user");
        var version = await VersionAsync();

        using var response = await PutAsync($"/admin/rbac/users/{UserId}/roles", new { roleIds = new[] { editor.Id, userRole } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new[] { editor.Id, userRole }.Order(), (await ReadAsync<UserRolesBody>(response)).RoleIds);
        Assert.Equal(version + 1, await VersionAsync());
        using var get = await GetAsync($"/admin/rbac/users/{UserId}/roles");
        Assert.Equal(new[] { editor.Id, userRole }.Order(), (await ReadAsync<UserRolesBody>(get)).RoleIds);
    }

    [Fact]
    public async Task Replace_WithEmptyList_RemovesEveryRole()
    {
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(UserId, "users", "read"));

        using var response = await PutAsync($"/admin/rbac/users/{UserId}/roles", new { roleIds = Array.Empty<Guid>() });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await ReadAsync<UserRolesBody>(response)).RoleIds);
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(UserId, "users", "read"));
    }

    [Fact]
    public async Task Replace_Errors()
    {
        var userRole = await RoleIdAsync("user");

        using var missingArray = await PutAsync($"/admin/rbac/users/{UserId}/roles", new { });
        using var repeated = await PutAsync($"/admin/rbac/users/{UserId}/roles", new { roleIds = new[] { userRole, userRole } });
        using var malformed = await PutAsync($"/admin/rbac/users/{UserId}/roles", new { roleIds = new[] { "x" } });
        using var unknownRole = await PutAsync($"/admin/rbac/users/{UserId}/roles", new { roleIds = new[] { Guid.NewGuid() } });
        using var unknownUser = await PutAsync($"/admin/rbac/users/{Guid.NewGuid()}/roles", new { roleIds = new[] { userRole } });

        Assert.Equal(HttpStatusCode.BadRequest, missingArray.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownRole.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownUser.StatusCode);
    }

    [Fact]
    public async Task LastManager_CannotLoseRbacManage_AndNothingChanges()
    {
        var version = await VersionAsync();
        var adminRole = await RoleIdAsync("admin");
        using var grants = await GetAsync("/admin/rbac/grants");
        var rbacGrant = (await ReadAsync<GrantBody[]>(grants)).Single(g => g.RoleId == adminRole && g.PermissionId == PermissionIdAsync("rbac").Result);

        using var ownRoles = await PutAsync($"/admin/rbac/users/{AdminId}/roles", new { roleIds = Array.Empty<Guid>() });
        using var deleteGrant = await DeleteAsync($"/admin/rbac/grants/{rbacGrant.Id}");
        using var renamePermission = await PutAsync($"/admin/rbac/permissions/{await PermissionIdAsync("rbac")}", new { name = "rbac2", actions = new[] { "manage" } });
        using var regrantToOtherRole = await PutAsync($"/admin/rbac/grants/{rbacGrant.Id}", new { roleId = await RoleIdAsync("user"), permissionId = await PermissionIdAsync("rbac") });

        foreach (var response in new[] { ownRoles, deleteGrant, renamePermission })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("last_rbac_manager", (await ProblemAsync(response)).Code);
        }

        // Moving rbac@manage to the "user" role keeps a manager (both users have it), so it is allowed.
        Assert.Equal(HttpStatusCode.OK, regrantToOtherRole.StatusCode);
        Assert.Equal(version + 1, await VersionAsync());
        await using var db = NewDb();
        Assert.True(await db.UserRoles.AnyAsync(ur => ur.UserId == AdminId && ur.RoleId == adminRole));
    }

    [Fact]
    public async Task InactiveUsers_DoNotCountAsManagers()
    {
        var blockedAdmin = await AddUserAsync(UserStatus.Blocked);
        var adminRole = await RoleIdAsync("admin");
        using (var assign = await PutAsync($"/admin/rbac/users/{blockedAdmin}/roles", new { roleIds = new[] { adminRole } }))
        {
            Assert.Equal(HttpStatusCode.OK, assign.StatusCode);
        }

        using var response = await PutAsync($"/admin/rbac/users/{AdminId}/roles", new { roleIds = Array.Empty<Guid>() });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("last_rbac_manager", (await ProblemAsync(response)).Code);
    }

    [Fact]
    public async Task WithAnotherActiveManager_AdminCanDropOwnRole_AndLosesAccessImmediately()
    {
        var adminRole = await RoleIdAsync("admin");
        using (await PutAsync($"/admin/rbac/users/{UserId}/roles", new { roleIds = new[] { adminRole } }))
        {
        }

        using var drop = await PutAsync($"/admin/rbac/users/{AdminId}/roles", new { roleIds = Array.Empty<Guid>() });
        using var after = await GetAsync("/admin/rbac/roles");

        Assert.Equal(HttpStatusCode.OK, drop.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, after.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/admin/rbac/roles")]
    [InlineData("POST", "/admin/rbac/roles")]
    [InlineData("PUT", "/admin/rbac/roles/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/admin/rbac/roles/not-even-an-id")]
    [InlineData("GET", "/admin/rbac/permissions")]
    [InlineData("DELETE", "/admin/rbac/permissions/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/admin/rbac/grants")]
    [InlineData("PUT", "/admin/rbac/grants/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/admin/rbac/users/00000000-0000-0000-0000-000000000001/roles")]
    [InlineData("PUT", "/admin/rbac/users/00000000-0000-0000-0000-000000000001/roles")]
    public async Task WithoutRbacManage_Returns403_BeforeValidationOrLookup(string method, string path)
    {
        var version = await VersionAsync();

        using var forbidden = await SendAsync(new HttpMethod(method), path, new { name = "x" }, UserId);
        using var anonymous = await SendAsync(new HttpMethod(method), path, new { name = "x" }, anonymous: true);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("forbidden", (await ProblemAsync(forbidden)).Code);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(version, await VersionAsync());
    }

    [Fact]
    public async Task Cors_AllowsPutAndDeleteForTheFrontend()
    {
        await using var api = new ApiFactory(ConnectionString, new Dictionary<string, string?> { ["FRONTEND_ORIGIN"] = "https://app.example.com" });
        using var client = api.CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/admin/rbac/roles/1");
        request.Headers.Add("Origin", "https://app.example.com");
        request.Headers.Add("Access-Control-Request-Method", "DELETE");

        using var response = await client.SendAsync(request);

        Assert.Contains("DELETE", string.Join(",", response.Headers.GetValues("Access-Control-Allow-Methods")));
    }
}
