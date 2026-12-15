using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using Microsoft.EntityFrameworkCore;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

/// <summary>
/// Gives a user who becomes <c>active</c> the default <c>user</c> role. The assignment is only added
/// to the caller's <see cref="AppDbContext"/>: it is committed by the same <c>SaveChanges</c> (one
/// transaction) as the status change, or not at all. What the role grants is decided by RBAC.
/// <para>
/// The policy version is not incremented: user role assignments are not part of the snapshot and are
/// read per access check, and a version bump per registration would reload the policy on every
/// instance and serialize registrations on the <c>rbac_policy_state</c> row.
/// </para>
/// </summary>
public sealed class DefaultRoleAssignment(AppDbContext db, ILogger<DefaultRoleAssignment> logger)
{
    /// <summary>
    /// Stages the <c>user</c> role for <paramref name="userId"/> unless it is already assigned.
    /// Before the RBAC bootstrap there is no such role: nothing is staged and the bootstrap assigns it later.
    /// </summary>
    public async Task StageAsync(Guid userId, CancellationToken cancellationToken)
    {
        var roleId = await db.Roles
            .Where(r => r.Name == RbacCatalog.Roles.User)
            .Select(r => (Guid?)r.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (roleId is not { } id)
        {
            logger.DefaultRoleMissing(userId);
            return;
        }

        if (!await db.UserRoles.AnyAsync(ur => ur.UserId == userId && ur.RoleId == id, cancellationToken))
        {
            db.UserRoles.Add(new UserRole { UserId = userId, RoleId = id });
        }
    }
}
