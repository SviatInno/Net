using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Persistence;

internal sealed class PostgresRbacManagerGuard(AppDbContext db) : IRbacManagerGuard
{
    public Task LockAsync(CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM rbac_policy_state WHERE id = {RbacPolicyState.SingletonId} FOR UPDATE", cancellationToken);

    public Task<bool> HasActiveManagerAsync(CancellationToken cancellationToken)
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
}
