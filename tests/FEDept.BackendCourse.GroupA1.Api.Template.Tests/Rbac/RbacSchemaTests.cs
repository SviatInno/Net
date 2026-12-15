using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>The RBAC schema itself enforces uniqueness, references and name format (task A1).</summary>
[Collection(PostgresCollection.Name)]
public sealed class RbacSchemaTests(PostgresFixture postgres)
{
    private AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(postgres.ConnectionString).Options);

    private static string UniqueName(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private static Role NewRole(string? name = null) => new()
    {
        Id = Guid.NewGuid(),
        Name = name ?? UniqueName("role"),
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private static Permission NewPermission(params string[] actions)
    {
        var permission = new Permission
        {
            Id = Guid.NewGuid(),
            Name = UniqueName("perm"),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        permission.Actions.AddRange(actions.Select(a => new PermissionAction { PermissionId = permission.Id, Action = a }));
        return permission;
    }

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

    private async Task<User> AddUserAsync()
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = TestData.NewEmail(),
            PasswordHash = "not-a-real-hash",
            Status = UserStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await using var db = NewDb();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task SaveAsync(params object[] entities)
    {
        await using var db = NewDb();
        db.AddRange(entities);
        await db.SaveChangesAsync();
    }

    private static async Task<PostgresException> AssertRejectedAsync(Func<Task> action, string sqlState)
    {
        var exception = await Assert.ThrowsAnyAsync<Exception>(action);
        var postgres = exception as PostgresException ?? Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(sqlState, postgres.SqlState);
        return postgres;
    }

    [Fact]
    public async Task PolicyState_IsSingleRow_WithNonNegativeVersion()
    {
        await using var db = NewDb();

        var state = Assert.Single(await db.RbacPolicyState.AsNoTracking().ToListAsync());
        Assert.Equal(RbacPolicyState.SingletonId, state.Id);
        Assert.True(state.Version >= 0);

        await AssertRejectedAsync(
            () => db.Database.ExecuteSqlRawAsync("INSERT INTO rbac_policy_state (id, version) VALUES (2, 0)"),
            PostgresErrorCodes.CheckViolation);
        await AssertRejectedAsync(
            () => db.Database.ExecuteSqlRawAsync("UPDATE rbac_policy_state SET version = -1"),
            PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task RoleName_IsUnique()
    {
        var name = UniqueName("dup");
        await SaveAsync(NewRole(name));

        var error = await AssertRejectedAsync(() => SaveAsync(NewRole(name)), PostgresErrorCodes.UniqueViolation);
        Assert.Equal(RbacModelConfiguration.RoleNameUniqueIndex, error.ConstraintName);
    }

    [Fact]
    public async Task PermissionName_IsUnique()
    {
        var first = NewPermission("read");
        await SaveAsync(first);
        var second = NewPermission("read");
        second.Name = first.Name;

        var error = await AssertRejectedAsync(() => SaveAsync(second), PostgresErrorCodes.UniqueViolation);
        Assert.Equal(RbacModelConfiguration.PermissionNameUniqueIndex, error.ConstraintName);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("1admin")]
    [InlineData("ad min")]
    [InlineData("")]
    public async Task Names_OutsideTheAllowedFormat_AreRejected(string name)
    {
        await AssertRejectedAsync(() => SaveAsync(NewRole(name)), PostgresErrorCodes.CheckViolation);

        var permission = NewPermission();
        permission.Name = name;
        await AssertRejectedAsync(() => SaveAsync(permission), PostgresErrorCodes.CheckViolation);

        await AssertRejectedAsync(() => SaveAsync(NewPermission(name)), PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task Action_IsUniqueWithinPermission()
    {
        var permission = NewPermission("read");
        await SaveAsync(permission);

        await AssertRejectedAsync(
            () => SaveAsync(new PermissionAction { PermissionId = permission.Id, Action = "read" }),
            PostgresErrorCodes.UniqueViolation);
    }

    [Fact]
    public async Task Grant_IsUniquePerRoleAndPermission()
    {
        var role = NewRole();
        var permission = NewPermission("read");
        await SaveAsync(role, permission, NewGrant(role, permission));

        var error = await AssertRejectedAsync(
            () => SaveAsync(NewGrant(role, permission, "read")),
            PostgresErrorCodes.UniqueViolation);
        Assert.Equal(RbacModelConfiguration.GrantRolePermissionUniqueIndex, error.ConstraintName);
    }

    [Fact]
    public async Task GrantAction_MustBelongToTheGrantsPermission()
    {
        var role = NewRole();
        var granted = NewPermission("read");
        var other = NewPermission("write");
        await SaveAsync(role, granted, other);

        // Unknown action of the granted permission.
        await AssertRejectedAsync(
            () => SaveAsync(NewGrant(role, granted, "write")),
            PostgresErrorCodes.ForeignKeyViolation);

        // An action of another permission cannot be attached to this grant.
        var grant = NewGrant(role, granted, "read");
        await SaveAsync(grant);
        await AssertRejectedAsync(
            () => SaveAsync(new RoleGrantAction { GrantId = grant.Id, PermissionId = other.Id, Action = "write" }),
            PostgresErrorCodes.ForeignKeyViolation);
    }

    [Fact]
    public async Task ActionUsedByExplicitGrant_CannotBeRemoved_UnusedActionCan()
    {
        var role = NewRole();
        var permission = NewPermission("read", "write");
        await SaveAsync(role, permission, NewGrant(role, permission, "read"));

        await using var db = NewDb();
        db.PermissionActions.Remove(await db.PermissionActions.SingleAsync(a => a.PermissionId == permission.Id && a.Action == "read"));
        await AssertRejectedAsync(() => db.SaveChangesAsync(), PostgresErrorCodes.ForeignKeyViolation);

        await using var other = NewDb();
        other.PermissionActions.Remove(await other.PermissionActions.SingleAsync(a => a.PermissionId == permission.Id && a.Action == "write"));
        await other.SaveChangesAsync();
    }

    [Fact]
    public async Task AllActionsGrant_DoesNotBlockActionRemoval()
    {
        var role = NewRole();
        var permission = NewPermission("read", "write");
        await SaveAsync(role, permission, NewGrant(role, permission));

        await using var db = NewDb();
        db.PermissionActions.Remove(await db.PermissionActions.SingleAsync(a => a.PermissionId == permission.Id && a.Action == "write"));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task RoleOrPermissionWithGrants_CannotBeDeleted()
    {
        var role = NewRole();
        var permission = NewPermission("read");
        await SaveAsync(role, permission, NewGrant(role, permission));

        await using var db = NewDb();
        await AssertRejectedAsync(
            () => db.Roles.Where(r => r.Id == role.Id).ExecuteDeleteAsync(),
            PostgresErrorCodes.ForeignKeyViolation);
        await AssertRejectedAsync(
            () => db.Permissions.Where(p => p.Id == permission.Id).ExecuteDeleteAsync(),
            PostgresErrorCodes.ForeignKeyViolation);
    }

    [Fact]
    public async Task DeletingGrant_RemovesItsActions()
    {
        var role = NewRole();
        var permission = NewPermission("read");
        var grant = NewGrant(role, permission, "read");
        await SaveAsync(role, permission, grant);

        await using var db = NewDb();
        await db.RoleGrants.Where(g => g.Id == grant.Id).ExecuteDeleteAsync();

        Assert.False(await db.RoleGrantActions.AnyAsync(a => a.GrantId == grant.Id));
    }

    [Fact]
    public async Task UnusedRoleAndPermission_CanBeDeleted_WithPermissionActions()
    {
        var role = NewRole();
        var permission = NewPermission("read", "write");
        await SaveAsync(role, permission);

        await using var db = NewDb();
        Assert.Equal(1, await db.Roles.Where(r => r.Id == role.Id).ExecuteDeleteAsync());
        Assert.Equal(1, await db.Permissions.Where(p => p.Id == permission.Id).ExecuteDeleteAsync());
        Assert.False(await db.PermissionActions.AnyAsync(a => a.PermissionId == permission.Id));
    }

    [Fact]
    public async Task UserRole_IsUnique_AndBlocksRoleDeletion()
    {
        var user = await AddUserAsync();
        var role = NewRole();
        await SaveAsync(role, new UserRole { UserId = user.Id, RoleId = role.Id });

        await AssertRejectedAsync(
            () => SaveAsync(new UserRole { UserId = user.Id, RoleId = role.Id }),
            PostgresErrorCodes.UniqueViolation);

        await using var db = NewDb();
        await AssertRejectedAsync(
            () => db.Roles.Where(r => r.Id == role.Id).ExecuteDeleteAsync(),
            PostgresErrorCodes.ForeignKeyViolation);
    }

    [Fact]
    public async Task UserRole_RequiresExistingUserAndRole()
    {
        var user = await AddUserAsync();

        await AssertRejectedAsync(
            () => SaveAsync(new UserRole { UserId = Guid.NewGuid(), RoleId = Guid.NewGuid() }),
            PostgresErrorCodes.ForeignKeyViolation);
        await AssertRejectedAsync(
            () => SaveAsync(new UserRole { UserId = user.Id, RoleId = Guid.NewGuid() }),
            PostgresErrorCodes.ForeignKeyViolation);
    }

    [Fact]
    public async Task UserCanHaveSeveralRoles()
    {
        var user = await AddUserAsync();
        var first = NewRole();
        var second = NewRole();
        await SaveAsync(first, second,
            new UserRole { UserId = user.Id, RoleId = first.Id },
            new UserRole { UserId = user.Id, RoleId = second.Id });

        await using var db = NewDb();
        Assert.Equal(2, await db.UserRoles.CountAsync(ur => ur.UserId == user.Id));
    }
}
