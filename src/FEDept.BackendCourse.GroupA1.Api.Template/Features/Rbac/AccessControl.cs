using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

public enum AccessDecision
{
    Allowed,

    /// <summary>No role of the user covers the permission and action: 403.</summary>
    Denied,

    /// <summary>The current policy could not be read or is inconsistent: 503, never a fallback to an old snapshot.</summary>
    Unavailable,
}

/// <summary>
/// <c>authorize(userId, permission, action)</c>. <paramref name="userId"/> must come from the verified
/// access token; <c>permission</c> and <c>action</c> are fixed by the protected endpoint. Roles are
/// never taken from the token. Every check compares the snapshot with the database version, so a
/// policy change applies to the next request without a restart or a new token.
/// </summary>
public sealed class AccessControl(AppDbContext db, RbacPolicyStore store, ILogger<AccessControl> logger)
{
    public async Task<AccessDecision> AuthorizeAsync(Guid userId, string permission, string action, CancellationToken cancellationToken)
    {
        try
        {
            var (version, roleIds) = await ReadVersionAndRolesAsync(userId, cancellationToken);
            var snapshot = await store.GetAsync(version, cancellationToken);
            // Names are compared as stored (normalized lower case); anything else is simply not found.
            return snapshot.Allows(roleIds, permission, action) ? AccessDecision.Allowed : AccessDecision.Denied;
        }
        catch (RbacPolicyInvalidException exception)
        {
            logger.PolicyUnavailable(exception.Message);
            return AccessDecision.Unavailable;
        }
        catch (Exception exception) when (DatabaseUnavailableExceptionHandler.IsDatabaseUnavailable(exception))
        {
            logger.PolicyUnavailable(exception.GetType().Name);
            return AccessDecision.Unavailable;
        }
    }

    /// <summary>The policy version and the user's roles in one statement (one consistent read).</summary>
    private async Task<(long Version, Guid[] RoleIds)> ReadVersionAndRolesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT s.version,
                       ARRAY(SELECT ur.role_id FROM user_roles ur WHERE ur.user_id = @user_id)
                FROM rbac_policy_state s
                WHERE s.id = @state_id
                """,
                connection);
            command.Parameters.AddWithValue("user_id", userId);
            command.Parameters.AddWithValue("state_id", RbacPolicyState.SingletonId);
            if (db.Database.CurrentTransaction?.GetDbTransaction() is NpgsqlTransaction transaction)
            {
                command.Transaction = transaction;
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new RbacPolicyInvalidException("policy_state_missing");
            }

            return (reader.GetInt64(0), reader.GetFieldValue<Guid[]>(1));
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
