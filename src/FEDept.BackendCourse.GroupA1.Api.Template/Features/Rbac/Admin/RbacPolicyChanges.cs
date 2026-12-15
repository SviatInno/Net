using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

/// <summary>What an admin operation is, for the audit log.</summary>
/// <param name="Name">Operation id, e.g. <c>ReplaceRole</c>.</param>
/// <param name="EntityType">role, permission, grant or user_roles.</param>
/// <param name="EntityId">Known for operations on an existing entity; for a create it comes from the result.</param>
public sealed record AdminOperation(Guid ActorUserId, string Name, string EntityType, string? EntityId);

/// <summary>
/// Runs every RBAC change the same way, so that the database stays the single source of truth:
/// <list type="number">
/// <item>one transaction, starting with a row lock on <c>rbac_policy_state</c>: admin changes are serialized,
/// so their checks (existence, usage, uniqueness) cannot race each other;</item>
/// <item>the change itself, then a check that at least one active user still has <c>rbac@manage</c>;</item>
/// <item><c>version + 1</c> and commit; any error rolls back data and version together;</item>
/// <item>after the commit, a best-effort reload of the snapshot. If it fails the change stays committed
/// and protected operations answer 503 until a reload succeeds; the admin request is not repeated.</item>
/// </list>
/// Constraint violations that slipped past the checks become 409, never an unhandled error.
/// </summary>
public sealed class RbacPolicyChanges(AppDbContext db, RbacPolicyStore store, ILogger<RbacPolicyChanges> logger)
{
    public async Task<RbacAdminResult<T>> ExecuteAsync<T>(
        AdminOperation operation,
        Func<CancellationToken, Task<RbacAdminResult<T>>> change,
        Func<T, Guid>? idOf,
        CancellationToken cancellationToken)
    {
        long version = 0;
        RbacAdminResult<T> committed;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var state = await db.RbacPolicyState
                .FromSql($"SELECT * FROM rbac_policy_state WHERE id = {RbacPolicyState.SingletonId} FOR UPDATE")
                .SingleAsync(cancellationToken);
            version = state.Version;

            RbacAdminResult<T> result;
            try
            {
                result = await change(cancellationToken);
                if (result.Error is null)
                {
                    await db.SaveChangesAsync(cancellationToken);
                    if (!await HasActiveManagerAsync(cancellationToken))
                    {
                        result = RbacAdminError.LastManager;
                    }
                }
            }
            catch (Exception exception) when (ToConflict(exception) is { } conflict)
            {
                result = conflict;
            }

            if (result.Error is { } error)
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.AdminRejected(operation.ActorUserId, operation.Name, operation.EntityType, operation.EntityId, version, error.Status, error.Code);
                return result;
            }

            state.Version++;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            version = state.Version;

            var entityId = idOf is not null && result.Value is { } value ? idOf(value).ToString() : operation.EntityId;
            logger.AdminChanged(operation.ActorUserId, operation.Name, operation.EntityType, entityId, version);
            committed = result;
        }
        catch (Exception exception) when (DatabaseUnavailableExceptionHandler.IsDatabaseUnavailable(exception))
        {
            logger.AdminRejected(operation.ActorUserId, operation.Name, operation.EntityType, operation.EntityId, version, StatusCodes.Status503ServiceUnavailable, "service_unavailable");
            throw;
        }

        await RefreshSnapshotAsync(cancellationToken);
        return committed;
    }

    /// <summary>Logs a rejected read-only admin operation (400/404); changes are logged by <see cref="ExecuteAsync{T}"/>.</summary>
    public void LogRejected(AdminOperation operation, RbacAdminError error) =>
        logger.AdminRejected(operation.ActorUserId, operation.Name, operation.EntityType, operation.EntityId,
            store.Current?.Version ?? -1, error.Status, error.Code);

    private async Task RefreshSnapshotAsync(CancellationToken cancellationToken)
    {
        try
        {
            await store.RefreshAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Logged by the store; the next access check retries.
        }
    }

    /// <summary>At least one active user has a role whose grant of <c>rbac</c> covers <c>manage</c>.</summary>
    private Task<bool> HasActiveManagerAsync(CancellationToken cancellationToken)
    {
        var active = UserStatusNames.ToName(UserStatus.Active);
        return db.Database.SqlQuery<bool>(
            $"""
            SELECT EXISTS (
                SELECT 1
                FROM user_roles ur
                JOIN users u ON u.id = ur.user_id AND u.status = {active}
                JOIN role_grants g ON g.role_id = ur.role_id
                JOIN permissions p ON p.id = g.permission_id AND p.name = {RbacCatalog.Permissions.Rbac}
                JOIN permission_actions pa ON pa.permission_id = p.id AND pa.action = {RbacCatalog.RbacActions.Manage}
                WHERE g.all_actions
                   OR EXISTS (SELECT 1 FROM role_grant_actions ga WHERE ga.grant_id = g.id AND ga.action = pa.action)
            ) AS "Value"
            """).SingleAsync(cancellationToken);
    }

    private static RbacAdminError? ToConflict(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is not PostgresException postgres)
            {
                continue;
            }

            return postgres.SqlState switch
            {
                PostgresErrorCodes.UniqueViolation => postgres.ConstraintName switch
                {
                    RbacModelConfiguration.RoleNameUniqueIndex => RbacAdminError.Conflict("role_name_taken", "A role with this name already exists."),
                    RbacModelConfiguration.PermissionNameUniqueIndex => RbacAdminError.Conflict("permission_name_taken", "A permission with this name already exists."),
                    RbacModelConfiguration.GrantRolePermissionUniqueIndex => RbacAdminError.Conflict("grant_exists", "This role already has a grant of this permission."),
                    _ => RbacAdminError.Conflict("conflict", "The change conflicts with the current configuration."),
                },
                PostgresErrorCodes.ForeignKeyViolation => RbacAdminError.Conflict("in_use", "The entity is in use or a referenced entity no longer exists."),
                _ => null,
            };
        }

        return null;
    }
}
