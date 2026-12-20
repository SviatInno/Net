namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

public sealed class RoleAdminService(IRoleRepository roles, IRbacPolicyChanges changes, TimeProvider time)
{
    public async Task<IReadOnlyList<RoleResponse>> ListAsync(CancellationToken cancellationToken) =>
        (await roles.ListAsync(cancellationToken)).Select(RoleResponse.From).ToList();

    public Task<RbacAdminResult<RoleResponse>> CreateAsync(Guid actor, RoleRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<RoleResponse>(
            AdminOperation.For(actor, "CreateRole", RbacAdminEntities.Role),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var name = validator.Name("name", request.Name);
                var description = validator.Description("description", request.Description);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (await roles.NameExistsAsync(name, ct))
                {
                    return NameTaken;
                }

                var now = time.GetUtcNow();
                var role = new Role { Id = Guid.CreateVersion7(now), Name = name, Description = description, CreatedAt = now, UpdatedAt = now };
                roles.Add(role);
                return RoleResponse.From(role);
            },
            r => r.Id,
            cancellationToken);

    public Task<RbacAdminResult<RoleResponse>> ReplaceAsync(Guid actor, string? roleId, RoleRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<RoleResponse>(
            AdminOperation.For(actor, "ReplaceRole", RbacAdminEntities.Role, roleId),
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

                if (await roles.FindAsync(id, ct) is not { } role)
                {
                    return RbacAdminError.NotFound(RbacAdminEntities.Role);
                }

                if (role.Name != name && await roles.NameExistsAsync(name, ct))
                {
                    return NameTaken;
                }

                role.Name = name;
                role.Description = description;
                role.UpdatedAt = time.GetUtcNow();
                return RoleResponse.From(role);
            },
            null,
            cancellationToken);

    public Task<RbacAdminResult<Unit>> DeleteAsync(Guid actor, string? roleId, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<Unit>(
            AdminOperation.For(actor, "DeleteRole", RbacAdminEntities.Role, roleId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("roleId", roleId);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (await roles.FindAsync(id, ct) is not { } role)
                {
                    return RbacAdminError.NotFound(RbacAdminEntities.Role);
                }

                if (await roles.HasGrantsAsync(id, ct))
                {
                    return RbacAdminError.Conflict("role_in_use", "The role has grants. Delete them first.");
                }

                if (await roles.HasUsersAsync(id, ct))
                {
                    return RbacAdminError.Conflict("role_in_use", "The role is assigned to users. Remove it from them first.");
                }

                roles.Remove(role);
                return default(Unit);
            },
            null,
            cancellationToken);

    private static RbacAdminError NameTaken =>
        RbacAdminError.Conflict("role_name_taken", "A role with this name already exists.");
}
