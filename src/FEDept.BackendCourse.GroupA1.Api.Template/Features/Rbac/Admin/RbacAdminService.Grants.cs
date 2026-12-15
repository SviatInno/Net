using Microsoft.EntityFrameworkCore;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

public sealed partial class RbacAdminService
{
    private const string GrantEntity = "grant";

    public async Task<IReadOnlyList<GrantResponse>> ListGrantsAsync(CancellationToken cancellationToken) =>
        (await db.RoleGrants.AsNoTracking().Include(g => g.Actions).OrderBy(g => g.CreatedAt).ThenBy(g => g.Id).ToListAsync(cancellationToken))
        .Select(GrantResponse.From)
        .ToList();

    public Task<RbacAdminResult<GrantResponse>> CreateGrantAsync(Guid actor, GrantRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<GrantResponse>(
            Operation(actor, "CreateGrant", GrantEntity),
            async ct =>
            {
                var valid = await ValidateGrantAsync(request, existingGrantId: null, ct);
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
                db.RoleGrants.Add(grant);
                return GrantResponse.From(grant);
            },
            g => g.Id,
            cancellationToken);

    /// <summary>Replaces role, permission and actions of a grant; the pair must stay unique.</summary>
    public Task<RbacAdminResult<GrantResponse>> ReplaceGrantAsync(Guid actor, string? grantId, GrantRequest request, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<GrantResponse>(
            Operation(actor, "ReplaceGrant", GrantEntity, grantId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("grantId", grantId);
                var valid = await ValidateGrantAsync(request, id, ct, validator);
                if (valid.Error is { } error)
                {
                    return error;
                }

                var (roleId, permissionId, actions) = valid.Value!;
                var existing = await db.RoleGrants.AsNoTracking().SingleAsync(g => g.Id == id, ct);
                var now = time.GetUtcNow();

                // (id, permission_id) is the key the explicit actions reference: drop them before the grant
                // row changes, then write the row with SQL (EF does not modify key columns).
                await db.RoleGrantActions.Where(a => a.GrantId == id).ExecuteDeleteAsync(ct);
                await db.RoleGrants.Where(g => g.Id == id).ExecuteUpdateAsync(s => s
                    .SetProperty(g => g.RoleId, roleId)
                    .SetProperty(g => g.PermissionId, permissionId)
                    .SetProperty(g => g.AllActions, actions.Count == 0)
                    .SetProperty(g => g.UpdatedAt, now), ct);
                var newActions = actions.Select(a => new RoleGrantAction { GrantId = id, PermissionId = permissionId, Action = a }).ToList();
                db.RoleGrantActions.AddRange(newActions);

                return GrantResponse.From(new RoleGrant
                {
                    Id = id,
                    RoleId = roleId,
                    PermissionId = permissionId,
                    AllActions = actions.Count == 0,
                    CreatedAt = existing.CreatedAt,
                    UpdatedAt = now,
                    Actions = newActions,
                });
            },
            null,
            cancellationToken);

    public Task<RbacAdminResult<Unit>> DeleteGrantAsync(Guid actor, string? grantId, CancellationToken cancellationToken) =>
        changes.ExecuteAsync<Unit>(
            Operation(actor, "DeleteGrant", GrantEntity, grantId),
            async ct =>
            {
                var validator = new RbacAdminValidator();
                var id = validator.Id("grantId", grantId);
                if (!validator.IsValid)
                {
                    return validator.Error;
                }

                if (await db.RoleGrants.Include(g => g.Actions).SingleOrDefaultAsync(g => g.Id == id, ct) is not { } grant)
                {
                    return RbacAdminError.NotFound(GrantEntity);
                }

                db.RoleGrants.Remove(grant);
                return default(Unit);
            },
            null,
            cancellationToken);

    private sealed record ValidGrant(Guid RoleId, Guid PermissionId, List<string> Actions);

    /// <summary>
    /// 400 for malformed input or an action the permission does not have; 404 for a missing grant,
    /// role or permission; 409 when another grant already has the pair. Returns the normalized values.
    /// </summary>
    private async Task<RbacAdminResult<ValidGrant>> ValidateGrantAsync(
        GrantRequest request, Guid? existingGrantId, CancellationToken ct, RbacAdminValidator? validator = null)
    {
        validator ??= new RbacAdminValidator();
        var roleId = validator.Id("roleId", request.RoleId);
        var permissionId = validator.Id("permissionId", request.PermissionId);
        var actions = validator.Actions("actions", request.Actions, required: false);
        if (!validator.IsValid)
        {
            return validator.Error;
        }

        if (existingGrantId is { } grantId && !await db.RoleGrants.AnyAsync(g => g.Id == grantId, ct))
        {
            return RbacAdminError.NotFound(GrantEntity);
        }

        if (!await db.Roles.AnyAsync(r => r.Id == roleId, ct))
        {
            return RbacAdminError.NotFound(RoleEntity);
        }

        var permissionActions = await db.PermissionActions
            .Where(a => a.PermissionId == permissionId)
            .Select(a => a.Action)
            .ToListAsync(ct);
        if (permissionActions.Count == 0 && !await db.Permissions.AnyAsync(p => p.Id == permissionId, ct))
        {
            return RbacAdminError.NotFound(PermissionEntity);
        }

        foreach (var action in actions.Where(a => !permissionActions.Contains(a)))
        {
            validator.Add("actions", $"Action '{action}' does not belong to the permission.");
        }

        if (!validator.IsValid)
        {
            return validator.Error;
        }

        if (await db.RoleGrants.AnyAsync(g => g.RoleId == roleId && g.PermissionId == permissionId && g.Id != existingGrantId, ct))
        {
            return RbacAdminError.Conflict("grant_exists", "This role already has a grant of this permission.");
        }

        return new ValidGrant(roleId, permissionId, actions);
    }
}
