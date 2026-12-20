namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

public sealed class UserRoleAdminService(IUserRoleRepository userRoles, IRoleRepository roles, IRbacPolicyChanges changes)
{
    public async Task<RbacAdminResult<UserRolesResponse>> GetAsync(Guid actor, string? userId, CancellationToken cancellationToken)
    {
        var validator = new RbacAdminValidator();
        var id = validator.Id("userId", userId);
        RbacAdminError? error = null;
        if (!validator.IsValid)
        {
            error = validator.Error;
        }
        else if (!await userRoles.UserExistsAsync(id, cancellationToken))
        {
            error = RbacAdminError.NotFound(RbacAdminEntities.User);
        }

        if (error is not null)
        {
            changes.LogRejected(AdminOperation.For(actor, "GetUserRoles", RbacAdminEntities.UserRoles, userId), error);
            return error;
        }

        return new UserRolesResponse(id, await userRoles.RoleIdsOfAsync(id, cancellationToken));
    }

    public Task<RbacAdminResult<UserRolesResponse>> ReplaceAsync(
        Guid actor, string? userId, UserRolesRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<UserRolesResponse>(
            AdminOperation.For(actor, "ReplaceUserRoles", RbacAdminEntities.UserRoles, userId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("userId", userId);
                var roleIds = validator.Ids("roleIds", request.RoleIds);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (!await userRoles.UserExistsAsync(id, ct))
                {
                    return RbacAdminError.NotFound(RbacAdminEntities.User);
                }

                if (!await roles.AllExistAsync(roleIds, ct))
                {
                    return RbacAdminError.NotFound(RbacAdminEntities.Role);
                }

                await userRoles.ReplaceAsync(id, roleIds, ct);
                return new UserRolesResponse(id, roleIds.Order().ToList());
            },
            null,
            cancellationToken);
}
