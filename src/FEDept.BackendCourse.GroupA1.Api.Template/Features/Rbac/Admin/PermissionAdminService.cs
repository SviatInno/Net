namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

public sealed class PermissionAdminService(IPermissionRepository permissions, IRbacPolicyChanges changes, TimeProvider time)
{
    public async Task<IReadOnlyList<PermissionResponse>> ListAsync(CancellationToken cancellationToken) =>
        (await permissions.ListAsync(cancellationToken)).Select(PermissionResponse.From).ToList();

    public Task<RbacAdminResult<PermissionResponse>> CreateAsync(Guid actor, PermissionRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<PermissionResponse>(
            AdminOperation.For(actor, "CreatePermission", RbacAdminEntities.Permission),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var name = validator.Name("name", request.Name);
                var description = validator.Description("description", request.Description);
                var actions = validator.Actions("actions", request.Actions, required: true);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (await permissions.NameExistsAsync(name, ct))
                {
                    return NameTaken;
                }

                var now = time.GetUtcNow();
                var permission = new Permission { Id = Guid.CreateVersion7(now), Name = name, Description = description, CreatedAt = now, UpdatedAt = now };
                permission.Actions.AddRange(actions.Select(a => new PermissionAction { PermissionId = permission.Id, Action = a }));
                permissions.Add(permission);
                return PermissionResponse.From(permission);
            },
            p => p.Id,
            cancellationToken);

    public Task<RbacAdminResult<PermissionResponse>> ReplaceAsync(
        Guid actor, string? permissionId, PermissionRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<PermissionResponse>(
            AdminOperation.For(actor, "ReplacePermission", RbacAdminEntities.Permission, permissionId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("permissionId", permissionId);
                var name = validator.Name("name", request.Name);
                var description = validator.Description("description", request.Description);
                var actions = validator.Actions("actions", request.Actions, required: true);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (await permissions.FindAsync(id, ct) is not { } permission)
                {
                    return RbacAdminError.NotFound(RbacAdminEntities.Permission);
                }

                if (permission.Name != name && await permissions.NameExistsAsync(name, ct))
                {
                    return NameTaken;
                }

                var removed = permission.Actions.Where(a => !actions.Contains(a.Action)).ToList();
                if (removed.Count > 0
                    && await permissions.IsAnyActionGrantedExplicitlyAsync(id, removed.Select(a => a.Action).ToList(), ct))
                {
                    return RbacAdminError.Conflict("action_in_use", "An action being removed is granted explicitly to a role. Change that grant first.");
                }

                foreach (var action in removed)
                {
                    permission.Actions.Remove(action);
                }

                var existing = permission.Actions.Select(a => a.Action).ToHashSet(StringComparer.Ordinal);
                permission.Actions.AddRange(actions
                    .Where(a => !existing.Contains(a))
                    .Select(a => new PermissionAction { PermissionId = id, Action = a }));

                permission.Name = name;
                permission.Description = description;
                permission.UpdatedAt = time.GetUtcNow();
                return PermissionResponse.From(permission);
            },
            null,
            cancellationToken);

    public Task<RbacAdminResult<Unit>> DeleteAsync(Guid actor, string? permissionId, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<Unit>(
            AdminOperation.For(actor, "DeletePermission", RbacAdminEntities.Permission, permissionId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("permissionId", permissionId);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (await permissions.FindAsync(id, ct) is not { } permission)
                {
                    return RbacAdminError.NotFound(RbacAdminEntities.Permission);
                }

                if (await permissions.IsGrantedAsync(id, ct))
                {
                    return RbacAdminError.Conflict("permission_in_use", "The permission is granted to roles. Delete those grants first.");
                }

                permissions.Remove(permission);
                return default(Unit);
            },
            null,
            cancellationToken);

    private static RbacAdminError NameTaken =>
        RbacAdminError.Conflict("permission_name_taken", "A permission with this name already exists.");
}
