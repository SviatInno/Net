namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

public sealed class GrantAdminService(
    IGrantRepository grants,
    IRoleRepository roles,
    IPermissionRepository permissions,
    IRbacPolicyChanges changes,
    TimeProvider time)
{
    public async Task<IReadOnlyList<GrantResponse>> ListAsync(CancellationToken cancellationToken) =>
        (await grants.ListAsync(cancellationToken)).Select(GrantResponse.From).ToList();

    public Task<RbacAdminResult<GrantResponse>> CreateAsync(Guid actor, GrantRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<GrantResponse>(
            AdminOperation.For(actor, "CreateGrant", RbacAdminEntities.Grant),
            async ct =>
            {
                var valid = await ValidateAsync(request, existingGrantId: null, new RbacAdminValidator(), ct);
                if (valid.Error is { } error)
                {
                    return error;
                }

                var (roleId, permissionId, actions) = valid.Value!;
                var now = time.GetUtcNow();
                var grant = new RoleGrant
                {
                    Id = Guid.CreateVersion7(now),
                    RoleId = roleId,
                    PermissionId = permissionId,
                    AllActions = actions.Count == 0,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                grant.Actions.AddRange(actions.Select(a => new RoleGrantAction { GrantId = grant.Id, PermissionId = permissionId, Action = a }));
                grants.Add(grant);
                return GrantResponse.From(grant);
            },
            g => g.Id,
            cancellationToken);

    public Task<RbacAdminResult<GrantResponse>> ReplaceAsync(Guid actor, string? grantId, GrantRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<GrantResponse>(
            AdminOperation.For(actor, "ReplaceGrant", RbacAdminEntities.Grant, grantId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("grantId", grantId);
                var valid = await ValidateAsync(request, id, validator, ct);
                if (valid.Error is { } error)
                {
                    return error;
                }

                var (roleId, permissionId, actions) = valid.Value!;
                return GrantResponse.From(await grants.ReplaceAsync(id, roleId, permissionId, actions, time.GetUtcNow(), ct));
            },
            null,
            cancellationToken);

    public Task<RbacAdminResult<Unit>> DeleteAsync(Guid actor, string? grantId, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<Unit>(
            AdminOperation.For(actor, "DeleteGrant", RbacAdminEntities.Grant, grantId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("grantId", grantId);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (await grants.FindAsync(id, ct) is not { } grant)
                {
                    return RbacAdminError.NotFound(RbacAdminEntities.Grant);
                }

                grants.Remove(grant);
                return default(Unit);
            },
            null,
            cancellationToken);

    private sealed record ValidGrant(Guid RoleId, Guid PermissionId, List<string> Actions);

    private async Task<RbacAdminResult<ValidGrant>> ValidateAsync(
        GrantRequest request, Guid? existingGrantId, RbacAdminValidator validator, CancellationToken ct)
    {
        var roleId = validator.Id("roleId", request.RoleId);
        var permissionId = validator.Id("permissionId", request.PermissionId);
        var actions = validator.Actions("actions", request.Actions, required: false);
        if (!validator.IsValid)
        {
            return validator.Error;
        }

        if (existingGrantId is { } grantId && !await grants.ExistsAsync(grantId, ct))
        {
            return RbacAdminError.NotFound(RbacAdminEntities.Grant);
        }

        if (!await roles.ExistsAsync(roleId, ct))
        {
            return RbacAdminError.NotFound(RbacAdminEntities.Role);
        }

        var permissionActions = await permissions.ActionsOfAsync(permissionId, ct);
        if (permissionActions.Count == 0 && !await permissions.ExistsAsync(permissionId, ct))
        {
            return RbacAdminError.NotFound(RbacAdminEntities.Permission);
        }

        foreach (var action in actions.Where(a => !permissionActions.Contains(a)))
        {
            validator.Add("actions", $"Action '{action}' does not belong to the permission.");
        }

        if (!validator.IsValid)
        {
            return validator.Error;
        }

        if (await grants.PairExistsAsync(roleId, permissionId, existingGrantId, ct))
        {
            return RbacAdminError.Conflict("grant_exists", "This role already has a grant of this permission.");
        }

        return new ValidGrant(roleId, permissionId, actions);
    }
}
