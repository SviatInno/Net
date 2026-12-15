using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

public enum RbacBootstrapResult
{
    /// <summary>The initial configuration was created.</summary>
    Completed,

    /// <summary>RBAC already has roles or permissions: nothing was changed.</summary>
    AlreadyConfigured,

    /// <summary>RBAC is empty and <c>RBAC_BOOTSTRAP_ADMIN_USER_ID</c> is not set.</summary>
    AdminNotConfigured,

    /// <summary>RBAC is empty and the configured admin user does not exist.</summary>
    AdminNotFound,
}

/// <summary>
/// One-time initial RBAC configuration (no public operation). It runs only while RBAC has no roles
/// and no permissions, and only when the configured admin user exists, so a run that cannot make an
/// administrator leaves RBAC empty and can be repeated after the setting is fixed.
/// <para>
/// Everything is one transaction under a row lock on <c>rbac_policy_state</c>: concurrent instances
/// serialize, and the second one sees a non-empty configuration. The policy version is incremented.
/// </para>
/// </summary>
public sealed class RbacBootstrapper(
    AppDbContext db,
    IOptions<RbacOptions> options,
    TimeProvider time,
    ILogger<RbacBootstrapper> logger)
{
    public async Task<RbacBootstrapResult> RunAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var state = await db.RbacPolicyState
            .FromSql($"SELECT * FROM rbac_policy_state WHERE id = {RbacPolicyState.SingletonId} FOR UPDATE")
            .SingleAsync(cancellationToken);

        if (await db.Roles.AnyAsync(cancellationToken) || await db.Permissions.AnyAsync(cancellationToken))
        {
            logger.BootstrapAlreadyConfigured(state.Version);
            return RbacBootstrapResult.AlreadyConfigured;
        }

        if (options.Value.BootstrapAdminUserId is not { } adminUserId)
        {
            logger.BootstrapAdminNotConfigured();
            return RbacBootstrapResult.AdminNotConfigured;
        }

        if (!await db.Users.AnyAsync(u => u.Id == adminUserId, cancellationToken))
        {
            logger.BootstrapAdminNotFound(adminUserId);
            return RbacBootstrapResult.AdminNotFound;
        }

        var now = time.GetUtcNow();

        var rbac = NewPermission(RbacCatalog.Permissions.Rbac, "Management of roles, permissions and their assignments.",
            [RbacCatalog.RbacActions.Manage], now);
        var users = NewPermission(RbacCatalog.Permissions.Users, "Access to user accounts and profiles.",
            RbacCatalog.UserActions.All, now);

        var userRole = NewRole(RbacCatalog.Roles.User, "Default role of every active user.", now);
        var adminRole = NewRole(RbacCatalog.Roles.Admin, "RBAC administrator with access to every user.", now);

        db.AddRange(rbac, users, userRole, adminRole,
            NewGrant(userRole, users, RbacCatalog.UserActions.Own, now),
            NewGrant(adminRole, rbac, [RbacCatalog.RbacActions.Manage], now),
            // Every current and future action of "users".
            NewGrant(adminRole, users, [], now),
            new UserRole { UserId = adminUserId, RoleId = adminRole.Id });

        state.Version++;
        await db.SaveChangesAsync(cancellationToken);

        // RBAC was empty, so the admin is the only user with a role. Pending users get the default
        // role when they become active (registration), not here.
        var pending = UserStatusNames.ToName(UserStatus.Pending);
        var usersAssigned = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO user_roles (user_id, role_id)
            SELECT u.id, {userRole.Id} FROM users u
            WHERE u.status <> {pending} AND u.id <> {adminUserId}
            """,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        logger.BootstrapCompleted(adminUserId, usersAssigned, state.Version);
        return RbacBootstrapResult.Completed;
    }

    private static Permission NewPermission(string name, string description, IEnumerable<string> actions, DateTimeOffset now)
    {
        var permission = new Permission
        {
            Id = Guid.CreateVersion7(now),
            Name = name,
            Description = description,
            CreatedAt = now,
            UpdatedAt = now,
        };
        permission.Actions.AddRange(actions.Select(a => new PermissionAction { PermissionId = permission.Id, Action = a }));
        return permission;
    }

    private static Role NewRole(string name, string description, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        Name = name,
        Description = description,
        CreatedAt = now,
        UpdatedAt = now,
    };

    /// <param name="actions">Empty means every current and future action of the permission.</param>
    private static RoleGrant NewGrant(Role role, Permission permission, IReadOnlyCollection<string> actions, DateTimeOffset now)
    {
        var grant = new RoleGrant
        {
            Id = Guid.CreateVersion7(now),
            RoleId = role.Id,
            PermissionId = permission.Id,
            AllActions = actions.Count == 0,
            CreatedAt = now,
            UpdatedAt = now,
        };
        grant.Actions.AddRange(actions.Select(a => new RoleGrantAction { GrantId = grant.Id, PermissionId = permission.Id, Action = a }));
        return grant;
    }
}

/// <summary>
/// Runs the bootstrap once at startup, before the server accepts requests. A database outage is
/// logged and does not stop the application: RBAC then stays as it is, and protected operations
/// are denied or answered with 503 by the access check.
/// </summary>
internal sealed class RbacBootstrapHostedService(IServiceScopeFactory scopes, ILogger<RbacBootstrapper> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RbacBootstrapper>().RunAsync(cancellationToken);
        }
        catch (Exception exception) when (DatabaseUnavailableExceptionHandler.IsDatabaseUnavailable(exception))
        {
            logger.BootstrapFailed(exception.GetType().Name);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
