using Microsoft.EntityFrameworkCore;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

public sealed partial class RbacAdminService
{
    private const string UserRolesEntity = "user_roles";

    public async Task<RbacAdminResult<UserRolesResponse>> GetUserRolesAsync(Guid actor, string? userId, CancellationToken cancellationToken)
    {
        var validator = new RbacAdminValidator();
        var id = validator.Id("userId", userId);
        RbacAdminError? error = null;
        if (!validator.IsValid)
        {
            error = validator.Error;
        }
        else if (!await db.Users.AnyAsync(u => u.Id == id, cancellationToken))
        {
            error = RbacAdminError.NotFound("user");
        }

        if (error is not null)
        {
            changes.LogRejected(Operation(actor, "GetUserRoles", UserRolesEntity, userId), error);
            return error;
        }

        return new UserRolesResponse(id, await RoleIdsOfAsync(id, cancellationToken));
    }

    /// <summary>Replaces the whole list; an empty list removes every role of the user.</summary>
    public Task<RbacAdminResult<UserRolesResponse>> ReplaceUserRolesAsync(
        Guid actor, string? userId, UserRolesRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<UserRolesResponse>(
            Operation(actor, "ReplaceUserRoles", UserRolesEntity, userId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("userId", userId);
                var roleIds = validator.Ids("roleIds", request.RoleIds);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (!await db.Users.AnyAsync(u => u.Id == id, ct))
                {
                    return RbacAdminError.NotFound("user");
                }

                if (await db.Roles.CountAsync(r => roleIds.Contains(r.Id), ct) != roleIds.Count)
                {
                    return RbacAdminError.NotFound(RoleEntity);
                }

                var current = await db.UserRoles.Where(ur => ur.UserId == id).ToListAsync(ct);
                db.UserRoles.RemoveRange(current.Where(ur => !roleIds.Contains(ur.RoleId)));
                db.UserRoles.AddRange(roleIds
                    .Where(roleId => current.All(ur => ur.RoleId != roleId))
                    .Select(roleId => new UserRole { UserId = id, RoleId = roleId }));

                return new UserRolesResponse(id, roleIds.Order().ToList());
            },
            null,
            cancellationToken);

    /// <summary>Sorted in the application (as in the PUT response): .NET and PostgreSQL order UUIDs differently.</summary>
    private async Task<IReadOnlyList<Guid>> RoleIdsOfAsync(Guid userId, CancellationToken cancellationToken) =>
        (await db.UserRoles.Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).ToListAsync(cancellationToken))
        .Order()
        .ToList();
}
