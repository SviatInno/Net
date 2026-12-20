namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

public interface IRbacPolicyChanges
{
    Task<RbacAdminResult<T>> ExecuteAsync<T>(
        AdminOperation operation,
        Func<CancellationToken, Task<RbacAdminResult<T>>> change,
        Func<T, Guid>? idOf,
        CancellationToken cancellationToken);

    void LogRejected(AdminOperation operation, RbacAdminError error);
}

public interface IRoleRepository
{
    Task<IReadOnlyList<Role>> ListAsync(CancellationToken cancellationToken);

    Task<Role?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> AllExistAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<bool> NameExistsAsync(string name, CancellationToken cancellationToken);

    Task<bool> HasGrantsAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> HasUsersAsync(Guid id, CancellationToken cancellationToken);

    void Add(Role role);

    void Remove(Role role);
}

public interface IPermissionRepository
{
    Task<IReadOnlyList<Permission>> ListAsync(CancellationToken cancellationToken);

    Task<Permission?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> NameExistsAsync(string name, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> ActionsOfAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> IsGrantedAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> IsAnyActionGrantedExplicitlyAsync(Guid id, IReadOnlyCollection<string> actions, CancellationToken cancellationToken);

    void Add(Permission permission);

    void Remove(Permission permission);
}

public interface IGrantRepository
{
    Task<IReadOnlyList<RoleGrant>> ListAsync(CancellationToken cancellationToken);

    Task<RoleGrant?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> PairExistsAsync(Guid roleId, Guid permissionId, Guid? exceptGrantId, CancellationToken cancellationToken);

    void Add(RoleGrant grant);

    Task<RoleGrant> ReplaceAsync(
        Guid id, Guid roleId, Guid permissionId, IReadOnlyList<string> actions, DateTimeOffset now, CancellationToken cancellationToken);

    void Remove(RoleGrant grant);
}

public interface IUserRoleRepository
{
    Task<bool> UserExistsAsync(Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> RoleIdsOfAsync(Guid userId, CancellationToken cancellationToken);

    Task ReplaceAsync(Guid userId, IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken);
}
