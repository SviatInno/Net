using System.Net;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>/admin/rbac/roles (task A6).</summary>
[Collection(PostgresCollection.Name)]
public sealed class RbacRolesApiTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    [Fact]
    public async Task Create_NormalizesAndReturnsTheRole_AndIncrementsTheVersion()
    {
        var version = await VersionAsync();

        using var response = await PostAsync("/admin/rbac/roles", new { name = "  Editor ", description = "  Edits things.  " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var role = await ReadAsync<RoleBody>(response);
        Assert.Equal("editor", role.Name);
        Assert.Equal("Edits things.", role.Description);
        Assert.NotEqual(Guid.Empty, role.Id);
        Assert.Equal(TimeSpan.Zero, role.CreatedAt.Offset);
        Assert.Equal(version + 1, await VersionAsync());
        Assert.Equal(["id", "name", "description", "createdAt", "updatedAt"], await PropertyNamesAsync(response));
    }

    [Fact]
    public async Task Create_EmptyDescription_IsStoredAsNull()
    {
        var role = await CreateRoleAsync("viewer");
        using var response = await PostAsync("/admin/rbac/roles", new { name = "viewer2", description = "   " });

        Assert.Null(role.Description);
        Assert.Null((await ReadAsync<RoleBody>(response)).Description);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1st")]
    [InlineData("has space")]
    [InlineData("ünicode")]
    [InlineData("a2345678901234567890123456789012345678901234567890123456789012345")]
    public async Task Create_InvalidName_Returns400(string? name)
    {
        var version = await VersionAsync();

        using var response = await PostAsync("/admin/rbac/roles", new { name });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("validation_failed", problem.Code);
        Assert.Contains("name", problem.Errors!.Keys);
        Assert.Equal(version, await VersionAsync());
    }

    [Fact]
    public async Task Create_LongDescription_Returns400()
    {
        using var ok = await PostAsync("/admin/rbac/roles", new { name = "max", description = new string('x', 500) });
        using var tooLong = await PostAsync("/admin/rbac/roles", new { name = "over", description = new string('x', 501) });

        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Contains("description", (await ProblemAsync(tooLong)).Errors!.Keys);
    }

    [Fact]
    public async Task Create_TakenName_Returns409_AfterNormalization()
    {
        var version = await VersionAsync();

        using var response = await PostAsync("/admin/rbac/roles", new { name = " ADMIN" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("role_name_taken", (await ProblemAsync(response)).Code);
        Assert.Equal(version, await VersionAsync());
    }

    [Fact]
    public async Task List_ReturnsRolesByName()
    {
        await CreateRoleAsync("auditor");

        using var response = await GetAsync("/admin/rbac/roles");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["admin", "auditor", "user"], (await ReadAsync<RoleBody[]>(response)).Select(r => r.Name));
    }

    [Fact]
    public async Task Replace_ReplacesNameAndDescription()
    {
        var role = await CreateRoleAsync("old");

        using var response = await PutAsync($"/admin/rbac/roles/{role.Id}", new { name = "new" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var replaced = await ReadAsync<RoleBody>(response);
        Assert.Equal((role.Id, "new", (string?)null, role.CreatedAt), (replaced.Id, replaced.Name, replaced.Description, replaced.CreatedAt));
        Assert.True(replaced.UpdatedAt >= role.UpdatedAt);
    }

    [Fact]
    public async Task Replace_Errors()
    {
        var role = await CreateRoleAsync("editor");

        using var malformed = await PutAsync("/admin/rbac/roles/not-an-id", new { name = "x" });
        using var missing = await PutAsync($"/admin/rbac/roles/{Guid.NewGuid()}", new { name = "x" });
        using var taken = await PutAsync($"/admin/rbac/roles/{role.Id}", new { name = "user" });
        using var invalidBody = await PutAsync($"/admin/rbac/roles/{role.Id}", new { name = "" });

        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Contains("roleId", (await ProblemAsync(malformed)).Errors!.Keys);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("not_found", (await ProblemAsync(missing)).Code);
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal("role_name_taken", (await ProblemAsync(taken)).Code);
        Assert.Equal(HttpStatusCode.BadRequest, invalidBody.StatusCode);
    }

    [Fact]
    public async Task Delete_UnusedRole_Returns204()
    {
        var role = await CreateRoleAsync("temp");
        var version = await VersionAsync();

        using var response = await DeleteAsync($"/admin/rbac/roles/{role.Id}");
        using var again = await DeleteAsync($"/admin/rbac/roles/{role.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(version + 1, await VersionAsync());
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task Delete_RoleWithGrantsOrUsers_Returns409()
    {
        var withUsers = await CreateRoleAsync("assigned");
        using (var assign = await PutAsync($"/admin/rbac/users/{UserId}/roles", new { roleIds = new[] { withUsers.Id } }))
        {
            Assert.Equal(HttpStatusCode.OK, assign.StatusCode);
        }

        var version = await VersionAsync();

        using var granted = await DeleteAsync($"/admin/rbac/roles/{await RoleIdAsync(RbacCatalog.Roles.User)}");
        using var assigned = await DeleteAsync($"/admin/rbac/roles/{withUsers.Id}");

        Assert.Equal(HttpStatusCode.Conflict, granted.StatusCode);
        Assert.Equal("role_in_use", (await ProblemAsync(granted)).Code);
        Assert.Equal(HttpStatusCode.Conflict, assigned.StatusCode);
        Assert.Equal("role_in_use", (await ProblemAsync(assigned)).Code);
        Assert.Equal(version, await VersionAsync());
    }

    [Fact]
    public async Task Changes_AreAudited_WithoutDescriptions()
    {
        using var created = await PostAsync("/admin/rbac/roles", new { name = "audited", description = "secret-description-text" });
        var role = await ReadAsync<RoleBody>(created);
        using var rejected = await PostAsync("/admin/rbac/roles", new { name = "audited" });

        var logs = Api.Logs.Entries;
        Assert.Contains(logs, e => e.Contains("RBAC changed") && e.Contains("CreateRole") && e.Contains(role.Id.ToString()) && e.Contains(AdminId.ToString()));
        Assert.Contains(logs, e => e.Contains("RBAC admin operation rejected") && e.Contains("CreateRole") && e.Contains("409") && e.Contains("role_name_taken"));
        Assert.DoesNotContain(logs, e => e.Contains("secret-description-text"));
    }

    private static async Task<string[]> PropertyNamesAsync(HttpResponseMessage response)
    {
        using var document = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
    }
}
