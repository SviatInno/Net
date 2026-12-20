using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;
using Microsoft.EntityFrameworkCore;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Persistence;

internal sealed class EfRoleRepository(AppDbContext db) : IRoleRepository
{
    public async Task<IReadOnlyList<Role>> ListAsync(CancellationToken cancellationToken) =>
        await db.Roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync(cancellationToken);

    public Task<Role?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Roles.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.Roles.AnyAsync(r => r.Id == id, cancellationToken);

    public async Task<bool> AllExistAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Roles.CountAsync(r => ids.Contains(r.Id), cancellationToken) == ids.Count;

    public Task<bool> NameExistsAsync(string name, CancellationToken cancellationToken) =>
        db.Roles.AnyAsync(r => r.Name == name, cancellationToken);

    public Task<bool> HasGrantsAsync(Guid id, CancellationToken cancellationToken) =>
        db.RoleGrants.AnyAsync(g => g.RoleId == id, cancellationToken);

    public Task<bool> HasUsersAsync(Guid id, CancellationToken cancellationToken) =>
        db.UserRoles.AnyAsync(ur => ur.RoleId == id, cancellationToken);

    public void Add(Role role) => db.Roles.Add(role);

    public void Remove(Role role) => db.Roles.Remove(role);
}

internal sealed class EfPermissionRepository(AppDbContext db) : IPermissionRepository
{
    public async Task<IReadOnlyList<Permission>> ListAsync(CancellationToken cancellationToken) =>
        await db.Permissions.AsNoTracking().Include(p => p.Actions).OrderBy(p => p.Name).ToListAsync(cancellationToken);

    public Task<Permission?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Permissions.Include(p => p.Actions).SingleOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.Permissions.AnyAsync(p => p.Id == id, cancellationToken);

    public Task<bool> NameExistsAsync(string name, CancellationToken cancellationToken) =>
        db.Permissions.AnyAsync(p => p.Name == name, cancellationToken);

    public async Task<IReadOnlyList<string>> ActionsOfAsync(Guid id, CancellationToken cancellationToken) =>
        await db.PermissionActions.Where(a => a.PermissionId == id).Select(a => a.Action).ToListAsync(cancellationToken);

    public Task<bool> IsGrantedAsync(Guid id, CancellationToken cancellationToken) =>
        db.RoleGrants.AnyAsync(g => g.PermissionId == id, cancellationToken);

    public Task<bool> IsAnyActionGrantedExplicitlyAsync(Guid id, IReadOnlyCollection<string> actions, CancellationToken cancellationToken) =>
        db.RoleGrantActions.AnyAsync(a => a.PermissionId == id && actions.Contains(a.Action), cancellationToken);

    public void Add(Permission permission) => db.Permissions.Add(permission);

    public void Remove(Permission permission) => db.Permissions.Remove(permission);
}

internal sealed class EfGrantRepository(AppDbContext db) : IGrantRepository
{
    public async Task<IReadOnlyList<RoleGrant>> ListAsync(CancellationToken cancellationToken) =>
        await db.RoleGrants.AsNoTracking().Include(g => g.Actions).OrderBy(g => g.CreatedAt).ThenBy(g => g.Id).ToListAsync(cancellationToken);

    public Task<RoleGrant?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.RoleGrants.Include(g => g.Actions).SingleOrDefaultAsync(g => g.Id == id, cancellationToken);

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.RoleGrants.AnyAsync(g => g.Id == id, cancellationToken);

    public Task<bool> PairExistsAsync(Guid roleId, Guid permissionId, Guid? exceptGrantId, CancellationToken cancellationToken) =>
        db.RoleGrants.AnyAsync(g => g.RoleId == roleId && g.PermissionId == permissionId && g.Id != exceptGrantId, cancellationToken);

    public void Add(RoleGrant grant) => db.RoleGrants.Add(grant);

    public async Task<RoleGrant> ReplaceAsync(
        Guid id, Guid roleId, Guid permissionId, IReadOnlyList<string> actions, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var createdAt = await db.RoleGrants.Where(g => g.Id == id).Select(g => g.CreatedAt).SingleAsync(cancellationToken);
        var allActions = actions.Count == 0;

        // Actions reference (grant_id, permission_id), and EF cannot update key columns: delete, update with SQL, re-add.
        await db.RoleGrantActions.Where(a => a.GrantId == id).ExecuteDeleteAsync(cancellationToken);
        await db.RoleGrants.Where(g => g.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(g => g.RoleId, roleId)
            .SetProperty(g => g.PermissionId, permissionId)
            .SetProperty(g => g.AllActions, allActions)
            .SetProperty(g => g.UpdatedAt, now), cancellationToken);
        var newActions = actions.Select(a => new RoleGrantAction { GrantId = id, PermissionId = permissionId, Action = a }).ToList();
        db.RoleGrantActions.AddRange(newActions);

        return new RoleGrant
        {
            Id = id,
            RoleId = roleId,
            PermissionId = permissionId,
            AllActions = allActions,
            CreatedAt = createdAt,
            UpdatedAt = now,
            Actions = newActions,
        };
    }

    public void Remove(RoleGrant grant) => db.RoleGrants.Remove(grant);
}

internal sealed class EfUserRoleRepository(AppDbContext db) : IUserRoleRepository
{
    public Task<bool> UserExistsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AnyAsync(u => u.Id == userId, cancellationToken);

    public async Task<IReadOnlyList<Guid>> RoleIdsOfAsync(Guid userId, CancellationToken cancellationToken) =>
        // Sorted in .NET: PostgreSQL orders UUIDs differently.
        (await db.UserRoles.Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).ToListAsync(cancellationToken))
        .Order()
        .ToList();

    public async Task ReplaceAsync(Guid userId, IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken)
    {
        var current = await db.UserRoles.Where(ur => ur.UserId == userId).ToListAsync(cancellationToken);
        db.UserRoles.RemoveRange(current.Where(ur => !roleIds.Contains(ur.RoleId)));
        db.UserRoles.AddRange(roleIds
            .Where(roleId => current.All(ur => ur.RoleId != roleId))
            .Select(roleId => new UserRole { UserId = userId, RoleId = roleId }));
    }
}
