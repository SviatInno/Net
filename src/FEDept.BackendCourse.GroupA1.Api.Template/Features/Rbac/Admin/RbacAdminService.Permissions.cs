using Microsoft.EntityFrameworkCore;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

public sealed partial class RbacAdminService
{
    private const string PermissionEntity = "permission";

    public async Task<IReadOnlyList<PermissionResponse>> ListPermissionsAsync(CancellationToken cancellationToken) =>
        (await db.Permissions.AsNoTracking().Include(p => p.Actions).OrderBy(p => p.Name).ToListAsync(cancellationToken))
        .Select(PermissionResponse.From)
        .ToList();

    public Task<RbacAdminResult<PermissionResponse>> CreatePermissionAsync(Guid actor, PermissionRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<PermissionResponse>(
            Operation(actor, "CreatePermission", PermissionEntity),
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

                if (await db.Permissions.AnyAsync(p => p.Name == name, ct))
                {
                    return PermissionNameTaken;
                }

                var now = time.GetUtcNow();
                var permission = new Permission { Id = Guid.CreateVersion7(now), Name = name, Description = description, CreatedAt = now, UpdatedAt = now };
                permission.Actions.AddRange(actions.Select(a => new PermissionAction { PermissionId = permission.Id, Action = a }));
                db.Permissions.Add(permission);
                return PermissionResponse.From(permission);
            },
            p => p.Id,
            cancellationToken);

    /// <summary>
    /// Replaces name, description and the whole set of actions. Removing an action used by an explicit
    /// grant is a 409; all-actions grants simply cover the remaining ones, and new actions join only them.
    /// </summary>
    public Task<RbacAdminResult<PermissionResponse>> ReplacePermissionAsync(
        Guid actor, string? permissionId, PermissionRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<PermissionResponse>(
            Operation(actor, "ReplacePermission", PermissionEntity, permissionId),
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

                if (await db.Permissions.Include(p => p.Actions).SingleOrDefaultAsync(p => p.Id == id, ct) is not { } permission)
                {
                    return RbacAdminError.NotFound(PermissionEntity);
                }

                if (permission.Name != name && await db.Permissions.AnyAsync(p => p.Name == name, ct))
                {
                    return PermissionNameTaken;
                }

                var removed = permission.Actions.Where(a => !actions.Contains(a.Action)).ToList();
                var removedNames = removed.Select(a => a.Action).ToList();
                if (removedNames.Count > 0
                    && await db.RoleGrantActions.AnyAsync(a => a.PermissionId == id && removedNames.Contains(a.Action), ct))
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

    /// <summary>Only a permission without grants can be deleted; its actions go with it.</summary>
    public Task<RbacAdminResult<Unit>> DeletePermissionAsync(Guid actor, string? permissionId, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<Unit>(
            Operation(actor, "DeletePermission", PermissionEntity, permissionId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("permissionId", permissionId);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (await db.Permissions.Include(p => p.Actions).SingleOrDefaultAsync(p => p.Id == id, ct) is not { } permission)
                {
                    return RbacAdminError.NotFound(PermissionEntity);
                }

                if (await db.RoleGrants.AnyAsync(g => g.PermissionId == id, ct))
                {
                    return RbacAdminError.Conflict("permission_in_use", "The permission is granted to roles. Delete those grants first.");
                }

                db.Permissions.Remove(permission);
                return default(Unit);
            },
            null,
            cancellationToken);

    private static RbacAdminError PermissionNameTaken =>
        RbacAdminError.Conflict("permission_name_taken", "A permission with this name already exists.");
}
