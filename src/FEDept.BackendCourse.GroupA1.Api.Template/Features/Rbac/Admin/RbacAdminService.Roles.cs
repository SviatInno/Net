using Microsoft.EntityFrameworkCore;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

public sealed partial class RbacAdminService
{
    private const string RoleEntity = "role";

    public async Task<IReadOnlyList<RoleResponse>> ListRolesAsync(CancellationToken cancellationToken) =>
        (await db.Roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync(cancellationToken))
        .Select(RoleResponse.From)
        .ToList();

    public Task<RbacAdminResult<RoleResponse>> CreateRoleAsync(Guid actor, RoleRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<RoleResponse>(
            Operation(actor, "CreateRole", RoleEntity),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var name = validator.Name("name", request.Name);
                var description = validator.Description("description", request.Description);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (await db.Roles.AnyAsync(r => r.Name == name, ct))
                {
                    return RoleNameTaken;
                }

                var now = time.GetUtcNow();
                var role = new Role { Id = Guid.CreateVersion7(now), Name = name, Description = description, CreatedAt = now, UpdatedAt = now };
                db.Roles.Add(role);
                return RoleResponse.From(role);
            },
            r => r.Id,
            cancellationToken);

    public Task<RbacAdminResult<RoleResponse>> ReplaceRoleAsync(Guid actor, string? roleId, RoleRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<RoleResponse>(
            Operation(actor, "ReplaceRole", RoleEntity, roleId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("roleId", roleId);
                var name = validator.Name("name", request.Name);
                var description = validator.Description("description", request.Description);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (await db.Roles.SingleOrDefaultAsync(r => r.Id == id, ct) is not { } role)
                {
                    return RbacAdminError.NotFound(RoleEntity);
                }

                if (role.Name != name && await db.Roles.AnyAsync(r => r.Name == name, ct))
                {
                    return RoleNameTaken;
                }

                role.Name = name;
                role.Description = description;
                role.UpdatedAt = time.GetUtcNow();
                return RoleResponse.From(role);
            },
            null,
            cancellationToken);

    /// <summary>Only a role without grants and without users can be deleted.</summary>
    public Task<RbacAdminResult<Unit>> DeleteRoleAsync(Guid actor, string? roleId, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<Unit>(
            Operation(actor, "DeleteRole", RoleEntity, roleId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("roleId", roleId);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (await db.Roles.SingleOrDefaultAsync(r => r.Id == id, ct) is not { } role)
                {
                    return RbacAdminError.NotFound(RoleEntity);
                }

                if (await db.RoleGrants.AnyAsync(g => g.RoleId == id, ct))
                {
                    return RbacAdminError.Conflict("role_in_use", "The role has grants. Delete them first.");
                }

                if (await db.UserRoles.AnyAsync(ur => ur.RoleId == id, ct))
                {
                    return RbacAdminError.Conflict("role_in_use", "The role is assigned to users. Remove it from them first.");
                }

                db.Roles.Remove(role);
                return default(Unit);
            },
            null,
            cancellationToken);

    private static RbacAdminError RoleNameTaken =>
        RbacAdminError.Conflict("role_name_taken", "A role with this name already exists.");
}
