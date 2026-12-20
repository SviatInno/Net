using System.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Persistence;

internal sealed class PostgresRbacPolicyReader(AppDbContext db) : IRbacPolicyReader
{
    public async Task<(long Version, IReadOnlyCollection<Guid> RoleIds)> ReadVersionAndRolesAsync(Guid userId, CancellationToken cancellationToken)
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

    public Task<long> ReadVersionAsync(CancellationToken cancellationToken) =>
        db.RbacPolicyState.AsNoTracking().Select(s => s.Version).SingleAsync(cancellationToken);

    public async Task<RbacPolicyData> ReadPolicyAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var version = await ReadVersionAsync(cancellationToken);
        var roleIds = await db.Roles.AsNoTracking().Select(r => r.Id).ToListAsync(cancellationToken);
        var permissions = await db.Permissions.AsNoTracking()
            .Select(p => new RbacPolicySnapshot.PermissionData(p.Id, p.Name, p.Actions.Select(a => a.Action).ToList()))
            .ToListAsync(cancellationToken);
        var grants = await db.RoleGrants.AsNoTracking()
            .Select(g => new RbacPolicySnapshot.GrantData(g.RoleId, g.PermissionId, g.AllActions, g.Actions.Select(a => a.Action).ToList()))
            .ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new RbacPolicyData(version, roleIds, permissions, grants);
    }
}
