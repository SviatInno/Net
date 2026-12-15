using System.Net;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>Consistency of admin changes: serialization, version, and a committed change whose snapshot fails (1.3.6).</summary>
[Collection(PostgresCollection.Name)]
public sealed class RbacPolicyChangesTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    [Fact]
    public async Task ConcurrentChanges_AreSerialized_OneVersionEach()
    {
        var version = await VersionAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(i => PostAsync("/admin/rbac/roles", new { name = $"role-{i}" })));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal(version + 8, await VersionAsync());
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task ConcurrentCreatesOfTheSameName_OneWins_OthersGet409()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => PostAsync("/admin/rbac/roles", new { name = "same" })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task CommittedChange_WhoseSnapshotFails_StaysCommitted_ProtectedOperationsGet503UntilFixed()
    {
        // An unsupported direct edit without a version bump: the "user" grant claims all actions but still lists some.
        await using (var db = NewDb())
        {
            var userRole = await RoleIdAsync(RbacCatalog.Roles.User);
            await db.RoleGrants.Where(g => g.RoleId == userRole).ExecuteUpdateAsync(s => s.SetProperty(g => g.AllActions, true));
        }

        var version = await VersionAsync();

        // The admin change commits and bumps the version; reloading the snapshot then fails.
        using var created = await PostAsync("/admin/rbac/roles", new { name = "after" });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(version + 1, await VersionAsync());
        await using (var db = NewDb())
        {
            Assert.True(await db.Roles.AnyAsync(r => r.Name == "after"));
        }

        using var protectedCall = await GetAsync("/admin/rbac/roles");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, protectedCall.StatusCode);
        Assert.Contains(Api.Logs.Entries, e => e.Contains("RBAC policy snapshot rejected"));

        // Fixing the data (with a version bump) makes the next request load a valid snapshot.
        await using (var db = NewDb())
        {
            var userRole = await RoleIdAsync(RbacCatalog.Roles.User);
            await db.RoleGrants.Where(g => g.RoleId == userRole).ExecuteUpdateAsync(s => s.SetProperty(g => g.AllActions, false));
            await db.RbacPolicyState.ExecuteUpdateAsync(s => s.SetProperty(x => x.Version, x => x.Version + 1));
        }

        using var recovered = await GetAsync("/admin/rbac/roles");
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
    }

    [Fact]
    public async Task RejectedChange_LeavesDataAndVersion()
    {
        var version = await VersionAsync();
        var adminRole = await RoleIdAsync(RbacCatalog.Roles.Admin);
        var editor = await CreateRoleAsync("editor");
        version++;

        // Adds "editor" and removes "admin" in one change: the last-manager rule rejects all of it.
        using var response = await PutAsync($"/admin/rbac/users/{AdminId}/roles", new { roleIds = new[] { editor.Id } });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(version, await VersionAsync());
        await using var db = NewDb();
        Assert.Equal([adminRole], await db.UserRoles.Where(ur => ur.UserId == AdminId).Select(ur => ur.RoleId).ToListAsync());
    }
}
