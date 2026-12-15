using System.Net;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>/admin/rbac/permissions (A7) and /admin/rbac/grants (A8).</summary>
[Collection(PostgresCollection.Name)]
public sealed class RbacPermissionsAndGrantsApiTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    [Fact]
    public async Task CreatePermission_NormalizesNameAndActions()
    {
        using var response = await PostAsync("/admin/rbac/permissions", new { name = " Docs", description = "", actions = new[] { "Read", " write " } });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var permission = await ReadAsync<PermissionBody>(response);
        Assert.Equal(("docs", (string?)null), (permission.Name, permission.Description));
        Assert.Equal(["read", "write"], permission.Actions);
    }

    public static TheoryData<string?[]?> InvalidActions => new()
    {
        null,
        Array.Empty<string?>(),
        new[] { "read", "READ" },
        new[] { "read", "read" },
        new[] { "read", "" },
        new string?[] { "read", null },
        new[] { "bad action" },
        Enumerable.Range(0, 65).Select(i => (string?)$"a{i}").ToArray(),
    };

    [Theory]
    [MemberData(nameof(InvalidActions))]
    public async Task CreatePermission_InvalidActions_Returns400(string?[]? actions)
    {
        using var response = await PostAsync("/admin/rbac/permissions", new { name = "docs", actions });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("actions", (await ProblemAsync(response)).Errors!.Keys);
    }

    [Fact]
    public async Task CreatePermission_TakenName_Returns409()
    {
        using var response = await PostAsync("/admin/rbac/permissions", new { name = "USERS", actions = new[] { "read" } });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("permission_name_taken", (await ProblemAsync(response)).Code);
    }

    [Fact]
    public async Task ListPermissions_IncludesActions()
    {
        using var response = await GetAsync("/admin/rbac/permissions");

        var permissions = await ReadAsync<PermissionBody[]>(response);
        Assert.Equal(["rbac", "users"], permissions.Select(p => p.Name));
        Assert.Equal(["manage"], permissions[0].Actions);
        Assert.Equal(7, permissions[1].Actions.Length);
    }

    [Fact]
    public async Task ReplacePermission_NewActionJoinsOnlyAllActionsGrants()
    {
        var docs = await CreatePermissionAsync("docs", "read", "write");
        var owner = await CreateRoleAsync("owner");
        var reader = await CreateRoleAsync("reader");
        await CreateGrantAsync(owner.Id, docs.Id);
        await CreateGrantAsync(reader.Id, docs.Id, "read");
        var ownerUser = await AddUserAsync(Users.UserStatus.Active);
        var readerUser = await AddUserAsync(Users.UserStatus.Active);
        using (await PutAsync($"/admin/rbac/users/{ownerUser}/roles", new { roleIds = new[] { owner.Id } }))
        using (await PutAsync($"/admin/rbac/users/{readerUser}/roles", new { roleIds = new[] { reader.Id } }))
        {
        }

        using var response = await PutAsync($"/admin/rbac/permissions/{docs.Id}", new { name = "docs", actions = new[] { "read", "write", "share" } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["read", "share", "write"], (await ReadAsync<PermissionBody>(response)).Actions);
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(ownerUser, "docs", "share"));
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(readerUser, "docs", "share"));
    }

    [Fact]
    public async Task ReplacePermission_RemovingAnExplicitlyGrantedAction_Returns409()
    {
        var docs = await CreatePermissionAsync("docs", "read", "write");
        var reader = await CreateRoleAsync("reader");
        await CreateGrantAsync(reader.Id, docs.Id, "read");
        var version = await VersionAsync();

        using var response = await PutAsync($"/admin/rbac/permissions/{docs.Id}", new { name = "docs", actions = new[] { "write" } });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("action_in_use", (await ProblemAsync(response)).Code);
        Assert.Equal(version, await VersionAsync());
    }

    [Fact]
    public async Task ReplacePermission_RemovingAnActionOfAnAllActionsGrant_NarrowsIt()
    {
        var docs = await CreatePermissionAsync("docs", "read", "write");
        var owner = await CreateRoleAsync("owner");
        await CreateGrantAsync(owner.Id, docs.Id);
        var ownerUser = await AddUserAsync(Users.UserStatus.Active);
        using (await PutAsync($"/admin/rbac/users/{ownerUser}/roles", new { roleIds = new[] { owner.Id } }))
        {
        }

        using var response = await PutAsync($"/admin/rbac/permissions/{docs.Id}", new { name = "docs", actions = new[] { "read" } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(ownerUser, "docs", "read"));
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(ownerUser, "docs", "write"));
    }

    [Fact]
    public async Task ReplacePermission_Errors()
    {
        var docs = await CreatePermissionAsync("docs", "read");

        using var missing = await PutAsync($"/admin/rbac/permissions/{Guid.NewGuid()}", new { name = "x", actions = new[] { "read" } });
        using var taken = await PutAsync($"/admin/rbac/permissions/{docs.Id}", new { name = "users", actions = new[] { "read" } });
        using var noActions = await PutAsync($"/admin/rbac/permissions/{docs.Id}", new { name = "docs", actions = Array.Empty<string>() });

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noActions.StatusCode);
    }

    [Fact]
    public async Task DeletePermission_OnlyWithoutGrants()
    {
        var unused = await CreatePermissionAsync("unused", "read");

        using var granted = await DeleteAsync($"/admin/rbac/permissions/{await PermissionIdAsync("users")}");
        using var deleted = await DeleteAsync($"/admin/rbac/permissions/{unused.Id}");
        using var missing = await DeleteAsync($"/admin/rbac/permissions/{unused.Id}");

        Assert.Equal(HttpStatusCode.Conflict, granted.StatusCode);
        Assert.Equal("permission_in_use", (await ProblemAsync(granted)).Code);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task CreateGrant_AllOrExplicitActions()
    {
        var docs = await CreatePermissionAsync("docs", "read", "write");
        var first = await CreateRoleAsync("first");
        var second = await CreateRoleAsync("second");
        var third = await CreateRoleAsync("third");

        var omitted = await CreateGrantAsync(first.Id, docs.Id);
        using var emptyResponse = await PostAsync("/admin/rbac/grants", new { roleId = second.Id, permissionId = docs.Id, actions = Array.Empty<string>() });
        var explicitGrant = await CreateGrantAsync(third.Id, docs.Id, "WRITE", "read");

        Assert.True(omitted.AllActions);
        Assert.Empty(omitted.Actions);
        var empty = await ReadAsync<GrantBody>(emptyResponse);
        Assert.True(empty.AllActions);
        Assert.Empty(empty.Actions);
        Assert.False(explicitGrant.AllActions);
        Assert.Equal(["read", "write"], explicitGrant.Actions);
    }

    [Fact]
    public async Task CreateGrant_Errors()
    {
        var docs = await CreatePermissionAsync("docs", "read");
        var role = await CreateRoleAsync("reader");
        await CreateGrantAsync(role.Id, docs.Id, "read");

        using var duplicatePair = await PostAsync("/admin/rbac/grants", new { roleId = role.Id, permissionId = docs.Id });
        using var unknownRole = await PostAsync("/admin/rbac/grants", new { roleId = Guid.NewGuid(), permissionId = docs.Id });
        using var unknownPermission = await PostAsync("/admin/rbac/grants", new { roleId = role.Id, permissionId = Guid.NewGuid() });
        using var foreignAction = await PostAsync("/admin/rbac/grants", new { roleId = await RoleIdAsync("user"), permissionId = docs.Id, actions = new[] { "write" } });
        using var repeated = await PostAsync("/admin/rbac/grants", new { roleId = await RoleIdAsync("user"), permissionId = docs.Id, actions = new[] { "read", "read" } });
        using var malformed = await PostAsync("/admin/rbac/grants", new { roleId = "nope", permissionId = docs.Id });

        Assert.Equal(HttpStatusCode.Conflict, duplicatePair.StatusCode);
        Assert.Equal("grant_exists", (await ProblemAsync(duplicatePair)).Code);
        Assert.Equal(HttpStatusCode.NotFound, unknownRole.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownPermission.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, foreignAction.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Contains("roleId", (await ProblemAsync(malformed)).Errors!.Keys);
    }

    [Fact]
    public async Task ReplaceGrant_ChangesPermissionAndActions_AppliesToTheNextCheck()
    {
        var docs = await CreatePermissionAsync("docs", "read", "write");
        var reports = await CreatePermissionAsync("reports", "view");
        var role = await CreateRoleAsync("worker");
        var grant = await CreateGrantAsync(role.Id, docs.Id, "read");
        var worker = await AddUserAsync(Users.UserStatus.Active);
        using (await PutAsync($"/admin/rbac/users/{worker}/roles", new { roleIds = new[] { role.Id } }))
        {
        }

        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(worker, "docs", "read"));

        using var response = await PutAsync($"/admin/rbac/grants/{grant.Id}", new { roleId = role.Id, permissionId = reports.Id, actions = new[] { "view" } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var replaced = await ReadAsync<GrantBody>(response);
        Assert.Equal((grant.Id, reports.Id, false, grant.CreatedAt), (replaced.Id, replaced.PermissionId, replaced.AllActions, replaced.CreatedAt));
        Assert.Equal(["view"], replaced.Actions);
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(worker, "docs", "read"));
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(worker, "reports", "view"));

        using var list = await GetAsync("/admin/rbac/grants");
        Assert.Contains(await ReadAsync<GrantBody[]>(list), g => g.Id == grant.Id && g.PermissionId == reports.Id && g.Actions.SequenceEqual(["view"]));
    }

    [Fact]
    public async Task ReplaceGrant_ToAnExistingPair_Returns409_AndMissingGrant404()
    {
        var docs = await CreatePermissionAsync("docs", "read");
        var role = await CreateRoleAsync("reader");
        var grant = await CreateGrantAsync(role.Id, docs.Id);

        using var duplicate = await PutAsync($"/admin/rbac/grants/{grant.Id}", new { roleId = await RoleIdAsync("user"), permissionId = await PermissionIdAsync("users") });
        using var missing = await PutAsync($"/admin/rbac/grants/{Guid.NewGuid()}", new { roleId = role.Id, permissionId = docs.Id });

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task DeleteGrant_RemovesAccess()
    {
        var userRole = await RoleIdAsync(RbacCatalog.Roles.User);
        using var list = await GetAsync("/admin/rbac/grants");
        var grant = (await ReadAsync<GrantBody[]>(list)).Single(g => g.RoleId == userRole);
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(UserId, "users", "read"));

        using var response = await DeleteAsync($"/admin/rbac/grants/{grant.Id}");
        using var again = await DeleteAsync($"/admin/rbac/grants/{grant.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(UserId, "users", "read"));
    }
}
