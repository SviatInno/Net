using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>The one-time initial RBAC configuration at startup (task A2). Each test owns an empty database.</summary>
[Collection(PostgresCollection.Name)]
public sealed class RbacBootstrapTests(PostgresFixture postgres)
{
    private static AppDbContext NewDb(string connectionString) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);

    private static async Task<Guid> AddUserAsync(string connectionString, UserStatus status = UserStatus.Active)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = TestData.NewEmail(),
            PasswordHash = "not-a-real-hash",
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await using var db = NewDb(connectionString);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    /// <summary>Starts the application (and with it the bootstrap) against the given database.</summary>
    private static Task<ApiFactory> StartAsync(string connectionString, string? adminUserId)
    {
        var api = new ApiFactory(connectionString, new Dictionary<string, string?>
        {
            [RbacOptions.BootstrapAdminUserIdKey] = adminUserId,
        });
        _ = api.Services;
        return Task.FromResult(api);
    }

    private static async Task<long> VersionAsync(string connectionString)
    {
        await using var db = NewDb(connectionString);
        return (await db.RbacPolicyState.AsNoTracking().SingleAsync()).Version;
    }

    private static async Task<string[]> RoleNamesAsync(string connectionString, Guid userId)
    {
        await using var db = NewDb(connectionString);
        return await db.UserRoles
            .Where(ur => ur.UserId == userId)
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name)
            .OrderBy(n => n)
            .ToArrayAsync();
    }

    /// <summary>Actions a role is granted on a permission; <c>["*"]</c> for an all-actions grant, empty without a grant.</summary>
    private static async Task<string[]> GrantedAsync(AppDbContext db, string role, string permission)
    {
        var grant = await db.RoleGrants
            .Include(g => g.Actions)
            .Where(g => db.Roles.Any(r => r.Id == g.RoleId && r.Name == role)
                && db.Permissions.Any(p => p.Id == g.PermissionId && p.Name == permission))
            .SingleOrDefaultAsync();
        return grant is null ? []
            : grant.AllActions ? ["*"]
            : grant.Actions.Select(a => a.Action).Order().ToArray();
    }

    [Fact]
    public async Task EmptyConfiguration_CreatesCatalogRolesAndAssignments()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var adminId = await AddUserAsync(connectionString);
        var activeId = await AddUserAsync(connectionString);
        var blockedId = await AddUserAsync(connectionString, UserStatus.Blocked);
        var pendingId = await AddUserAsync(connectionString, UserStatus.Pending);

        await using var api = await StartAsync(connectionString, adminId.ToString());

        await using var db = NewDb(connectionString);
        var permissions = await db.Permissions.Include(p => p.Actions).AsNoTracking().ToListAsync();
        Assert.Equal(["rbac", "users"], permissions.Select(p => p.Name).Order());
        Assert.Equal(["manage"], permissions.Single(p => p.Name == "rbac").Actions.Select(a => a.Action));
        Assert.Equal(
            ["delete", "delete_any", "list", "read", "read_any", "update", "update_any"],
            permissions.Single(p => p.Name == "users").Actions.Select(a => a.Action).Order());

        Assert.Equal(["admin", "user"], await db.Roles.Select(r => r.Name).OrderBy(n => n).ToArrayAsync());
        Assert.Equal(["delete", "read", "update"], await GrantedAsync(db, "user", "users"));
        Assert.Empty(await GrantedAsync(db, "user", "rbac"));
        Assert.Equal(["manage"], await GrantedAsync(db, "admin", "rbac"));
        Assert.Equal(["*"], await GrantedAsync(db, "admin", "users"));

        Assert.Equal(["admin"], await RoleNamesAsync(connectionString, adminId));
        Assert.Equal(["user"], await RoleNamesAsync(connectionString, activeId));
        Assert.Equal(["user"], await RoleNamesAsync(connectionString, blockedId));
        Assert.Empty(await RoleNamesAsync(connectionString, pendingId));

        Assert.Equal(1, await VersionAsync(connectionString));
        Assert.Contains(api.Logs.Entries, e => e.Contains("RBAC bootstrap completed") && e.Contains(adminId.ToString()));
    }

    [Fact]
    public async Task SecondRun_ChangesNothing()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var adminId = await AddUserAsync(connectionString);
        await using (await StartAsync(connectionString, adminId.ToString()))
        {
        }

        // An admin removed through the API and a user registered meanwhile are not "fixed" by a restart.
        var laterUserId = await AddUserAsync(connectionString);
        await using (var db = NewDb(connectionString))
        {
            await db.UserRoles.Where(ur => ur.UserId == adminId).ExecuteDeleteAsync();
        }

        await using var api = await StartAsync(connectionString, adminId.ToString());

        Assert.Empty(await RoleNamesAsync(connectionString, adminId));
        Assert.Empty(await RoleNamesAsync(connectionString, laterUserId));
        Assert.Equal(1, await VersionAsync(connectionString));
        Assert.Contains(api.Logs.Entries, e => e.Contains("RBAC bootstrap skipped"));
    }

    [Fact]
    public async Task ExistingConfiguration_IsNotBootstrapped()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var adminId = await AddUserAsync(connectionString);
        await using (var db = NewDb(connectionString))
        {
            db.Roles.Add(new Role { Id = Guid.NewGuid(), Name = "custom", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        await using var api = await StartAsync(connectionString, adminId.ToString());

        await using var check = NewDb(connectionString);
        Assert.Equal(["custom"], await check.Roles.Select(r => r.Name).ToArrayAsync());
        Assert.False(await check.Permissions.AnyAsync());
        Assert.Empty(await RoleNamesAsync(connectionString, adminId));
        Assert.Equal(0, await VersionAsync(connectionString));
    }

    [Fact]
    public async Task WithoutAdminSetting_RbacStaysEmpty_AndRunsOnceConfigured()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var adminId = await AddUserAsync(connectionString);

        await using (var api = await StartAsync(connectionString, adminUserId: null))
        {
            Assert.Contains(api.Logs.Entries, e => e.Contains("RBAC bootstrap waiting") && e.Contains(RbacOptions.BootstrapAdminUserIdKey));
        }

        await using (var db = NewDb(connectionString))
        {
            Assert.False(await db.Roles.AnyAsync());
            Assert.False(await db.Permissions.AnyAsync());
        }

        Assert.Equal(0, await VersionAsync(connectionString));

        await using (await StartAsync(connectionString, adminId.ToString()))
        {
        }

        Assert.Equal(["admin"], await RoleNamesAsync(connectionString, adminId));
        Assert.Equal(1, await VersionAsync(connectionString));
    }

    [Fact]
    public async Task UnknownAdminUser_LeavesRbacEmpty()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var userId = await AddUserAsync(connectionString);
        var missingId = Guid.NewGuid();

        await using var api = await StartAsync(connectionString, missingId.ToString());

        await using var db = NewDb(connectionString);
        Assert.False(await db.Roles.AnyAsync());
        Assert.False(await db.Permissions.AnyAsync());
        Assert.Empty(await RoleNamesAsync(connectionString, userId));
        Assert.Equal(0, await VersionAsync(connectionString));
        Assert.Contains(api.Logs.Entries, e => e.Contains("does not exist") && e.Contains(missingId.ToString()));
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task MalformedAdminSetting_StopsStartup(string value)
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(connectionString, new Dictionary<string, string?>
        {
            [RbacOptions.BootstrapAdminUserIdKey] = value,
        });

        var exception = Assert.ThrowsAny<Exception>(() => api.CreateClient());
        var validation = exception as OptionsValidationException ?? Assert.IsType<OptionsValidationException>(exception.InnerException);
        Assert.Contains(RbacOptions.BootstrapAdminUserIdKey, validation.Message);
        Assert.DoesNotContain(value, validation.Message);
    }

    [Fact]
    public async Task ConcurrentRuns_BootstrapExactlyOnce()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var adminId = await AddUserAsync(connectionString);
        await AddUserAsync(connectionString);

        // The application's own startup run is disabled by leaving the setting empty; the
        // runs under test use their own options.
        await using var api = await StartAsync(connectionString, adminUserId: null);
        var options = Options.Create(new RbacOptions { BootstrapAdminUserId = adminId });

        async Task<RbacBootstrapResult> RunAsync()
        {
            await using var db = NewDb(connectionString);
            var logger = api.Services.GetRequiredService<ILogger<RbacBootstrapper>>();
            return await new RbacBootstrapper(db, options, TimeProvider.System, logger).RunAsync(CancellationToken.None);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(RunAsync)));

        Assert.Single(results, r => r == RbacBootstrapResult.Completed);
        Assert.All(results.Where(r => r != RbacBootstrapResult.Completed), r => Assert.Equal(RbacBootstrapResult.AlreadyConfigured, r));
        Assert.Equal(1, await VersionAsync(connectionString));
        await using var db = NewDb(connectionString);
        Assert.Equal(2, await db.Roles.CountAsync());
        Assert.Equal(2, await db.UserRoles.CountAsync());
    }

    [Fact]
    public void DatabaseUnavailable_DoesNotStopStartup()
    {
        using var api = new ApiFactory(
            "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=3",
            new Dictionary<string, string?> { [RbacOptions.BootstrapAdminUserIdKey] = Guid.NewGuid().ToString() });

        using var client = api.CreateClient();

        Assert.Contains(api.Logs.Entries, e => e.Contains("RBAC bootstrap failed"));
    }
}
