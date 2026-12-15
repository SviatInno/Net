using System.Net;
using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>
/// <c>authorize(userId, permission, action)</c> against a real database: snapshot loading, version
/// check, dynamic updates and failures (task A3). Each test owns an empty database.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class AccessControlTests(PostgresFixture postgres) : IAsyncLifetime
{
    private string _connectionString = null!;
    private ApiFactory _api = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateDatabaseAsync();
        _api = new ApiFactory(_connectionString, new Dictionary<string, string?>());
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_connectionString).Options);

    private async Task<AccessDecision> AuthorizeAsync(Guid userId, string permission, string action)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccessControl>()
            .AuthorizeAsync(userId, permission, action, CancellationToken.None);
    }

    /// <summary>Applies a change the way the admin API will: data and <c>version + 1</c> in one transaction.</summary>
    private async Task ChangeAsync(Func<AppDbContext, Task> change)
    {
        await using var db = NewDb();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await change(db);
        await db.SaveChangesAsync();
        await db.RbacPolicyState.ExecuteUpdateAsync(s => s.SetProperty(x => x.Version, x => x.Version + 1));
        await transaction.CommitAsync();
    }

    private async Task<Guid> AddUserAsync()
    {
        var id = Guid.NewGuid();
        await using var db = NewDb();
        db.Users.Add(new User
        {
            Id = id,
            Email = TestData.NewEmail(),
            PasswordHash = "not-a-real-hash",
            Status = UserStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static Role NewRole(string name) =>
        new() { Id = Guid.NewGuid(), Name = name, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };

    private static Permission NewPermission(string name, params string[] actions)
    {
        var permission = new Permission { Id = Guid.NewGuid(), Name = name, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
        permission.Actions.AddRange(actions.Select(a => new PermissionAction { PermissionId = permission.Id, Action = a }));
        return permission;
    }

    /// <param name="actions">Empty: all actions.</param>
    private static RoleGrant NewGrant(Role role, Permission permission, params string[] actions)
    {
        var grant = new RoleGrant
        {
            Id = Guid.NewGuid(),
            RoleId = role.Id,
            PermissionId = permission.Id,
            AllActions = actions.Length == 0,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        grant.Actions.AddRange(actions.Select(a => new RoleGrantAction { GrantId = grant.Id, PermissionId = permission.Id, Action = a }));
        return grant;
    }

    private sealed record Policy(Guid UserId, Role Reader, Role Writer, Role Owner, Permission Docs);

    /// <summary>reader: docs@read; writer: docs@write; owner: all docs actions. The user has reader and writer.</summary>
    private async Task<Policy> SeedAsync()
    {
        var userId = await AddUserAsync();
        var docs = NewPermission("docs", "read", "write", "delete");
        var reader = NewRole("reader");
        var writer = NewRole("writer");
        var owner = NewRole("owner");
        await ChangeAsync(db =>
        {
            db.AddRange(docs, reader, writer, owner,
                NewGrant(reader, docs, "read"),
                NewGrant(writer, docs, "write"),
                NewGrant(owner, docs),
                new UserRole { UserId = userId, RoleId = reader.Id },
                new UserRole { UserId = userId, RoleId = writer.Id });
            return Task.CompletedTask;
        });
        return new Policy(userId, reader, writer, owner, docs);
    }

    [Fact]
    public async Task AnyRoleWithTheAction_Allows_OtherwiseDenied()
    {
        var policy = await SeedAsync();

        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(policy.UserId, "docs", "read"));
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(policy.UserId, "docs", "write"));
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(policy.UserId, "docs", "delete"));
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(policy.UserId, "users", "read"));
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(policy.UserId, "DOCS", "read"));
    }

    [Fact]
    public async Task UserWithoutRoles_IsDenied()
    {
        await SeedAsync();
        var other = await AddUserAsync();

        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(other, "docs", "read"));
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(Guid.NewGuid(), "docs", "read"));
    }

    [Fact]
    public async Task EmptyPolicy_DeniesEverything()
    {
        var userId = await AddUserAsync();

        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(userId, "users", "read"));
    }

    [Fact]
    public async Task AllActionsGrant_IncludesActionsAddedLater_ExplicitGrantDoesNot()
    {
        var policy = await SeedAsync();
        var ownerUser = await AddUserAsync();
        await ChangeAsync(db =>
        {
            db.UserRoles.Add(new UserRole { UserId = ownerUser, RoleId = policy.Owner.Id });
            return Task.CompletedTask;
        });
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(ownerUser, "docs", "publish"));

        await ChangeAsync(db =>
        {
            db.PermissionActions.Add(new PermissionAction { PermissionId = policy.Docs.Id, Action = "publish" });
            return Task.CompletedTask;
        });

        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(ownerUser, "docs", "publish"));
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(policy.UserId, "docs", "publish"));
    }

    [Fact]
    public async Task PolicyChange_AppliesToTheNextRequest_WithoutRestart()
    {
        var policy = await SeedAsync();
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(policy.UserId, "docs", "write"));

        // Remove the writer role from the user.
        await ChangeAsync(async db => await db.UserRoles
            .Where(ur => ur.UserId == policy.UserId && ur.RoleId == policy.Writer.Id)
            .ExecuteDeleteAsync());
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(policy.UserId, "docs", "write"));

        // Widen the reader grant to all actions.
        await ChangeAsync(async db =>
        {
            var grant = await db.RoleGrants.Include(g => g.Actions).SingleAsync(g => g.RoleId == policy.Reader.Id);
            grant.AllActions = true;
            grant.Actions.Clear();
        });
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(policy.UserId, "docs", "delete"));

        // Remove every role.
        await ChangeAsync(async db => await db.UserRoles.Where(ur => ur.UserId == policy.UserId).ExecuteDeleteAsync());
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(policy.UserId, "docs", "read"));
    }

    [Fact]
    public async Task SnapshotIsReused_WhileTheVersionIsUnchanged()
    {
        var policy = await SeedAsync();
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(policy.UserId, "docs", "read"));
        var store = _api.Services.GetRequiredService<RbacPolicyStore>();
        var snapshot = store.Current;

        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(policy.UserId, "docs", "write"));
        Assert.Same(snapshot, store.Current);

        // Grants changed without a version bump (unsupported direct edit): the snapshot is still used.
        await using (var db = NewDb())
        {
            await db.RoleGrantActions.Where(a => a.Action == "read").ExecuteDeleteAsync();
            await db.RoleGrants.Where(g => g.RoleId == policy.Reader.Id).ExecuteDeleteAsync();
        }

        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(policy.UserId, "docs", "read"));
        Assert.Same(snapshot, store.Current);
    }

    [Fact]
    public async Task InvalidPolicy_IsUnavailable_OldSnapshotIsNotUsed_AndRecovers()
    {
        var policy = await SeedAsync();
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(policy.UserId, "docs", "read"));

        // Committed but inconsistent: an all-actions grant that also lists actions.
        await ChangeAsync(async db => await db.RoleGrants
            .Where(g => g.RoleId == policy.Reader.Id)
            .ExecuteUpdateAsync(g => g.SetProperty(x => x.AllActions, true)));

        Assert.Equal(AccessDecision.Unavailable, await AuthorizeAsync(policy.UserId, "docs", "read"));
        Assert.Equal(AccessDecision.Unavailable, await AuthorizeAsync(policy.UserId, "docs", "delete"));
        Assert.Contains(_api.Logs.Entries, e => e.Contains("RBAC policy snapshot rejected: grant_actions_mismatch"));

        // The change stays in the database; once the data is consistent the next request reloads it.
        await ChangeAsync(async db => await db.RoleGrantActions
            .Where(a => a.Action == "read")
            .ExecuteDeleteAsync());

        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(policy.UserId, "docs", "delete"));
    }

    [Fact]
    public async Task RolledBackChange_KeepsTheOldPolicyAndVersion()
    {
        var policy = await SeedAsync();
        long before;
        await using (var db = NewDb())
        {
            before = (await db.RbacPolicyState.AsNoTracking().SingleAsync()).Version;
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.UserRoles.Where(ur => ur.UserId == policy.UserId).ExecuteDeleteAsync();
            await db.RbacPolicyState.ExecuteUpdateAsync(s => s.SetProperty(x => x.Version, x => x.Version + 1));
            await transaction.RollbackAsync();
        }

        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(policy.UserId, "docs", "read"));
        await using var check = NewDb();
        Assert.Equal(before, (await check.RbacPolicyState.AsNoTracking().SingleAsync()).Version);
    }

    [Fact]
    public async Task ConcurrentRequests_LoadTheNewVersionOnce()
    {
        var policy = await SeedAsync();
        await AuthorizeAsync(policy.UserId, "docs", "read");
        await ChangeAsync(db =>
        {
            db.PermissionActions.Add(new PermissionAction { PermissionId = policy.Docs.Id, Action = "share" });
            return Task.CompletedTask;
        });
        var loadsBefore = _api.Logs.Entries.Count(e => e.Contains("RBAC policy snapshot loaded"));

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => AuthorizeAsync(policy.UserId, "docs", "read"))));

        Assert.All(results, r => Assert.Equal(AccessDecision.Allowed, r));
        Assert.Equal(loadsBefore + 1, _api.Logs.Entries.Count(e => e.Contains("RBAC policy snapshot loaded")));
    }

    [Fact]
    public async Task Readiness_IsHealthy_WhenThePolicyLoads()
    {
        await SeedAsync();
        using var client = _api.CreateApiClient();

        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Readiness_IsUnhealthy_WhileThePolicyIsInvalid()
    {
        var policy = await SeedAsync();
        await ChangeAsync(async db => await db.RoleGrants
            .Where(g => g.RoleId == policy.Writer.Id)
            .ExecuteUpdateAsync(g => g.SetProperty(x => x.AllActions, true)));
        using var client = _api.CreateApiClient();

        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("grant", await response.Content.ReadAsStringAsync());
    }
}

/// <summary>Without a database there is no current policy: never "allowed", readiness fails.</summary>
public sealed class AccessControlDatabaseUnavailableTests : IAsyncLifetime
{
    private readonly ApiFactory _api = new(
        "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=3",
        new Dictionary<string, string?>());

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task AccessCheck_IsUnavailable()
    {
        await using var scope = _api.Services.CreateAsyncScope();

        var decision = await scope.ServiceProvider.GetRequiredService<AccessControl>()
            .AuthorizeAsync(Guid.NewGuid(), "users", "read", CancellationToken.None);

        Assert.Equal(AccessDecision.Unavailable, decision);
    }

    [Fact]
    public async Task Readiness_Returns503()
    {
        using var client = _api.CreateApiClient();

        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}
