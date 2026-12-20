namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

public interface IRbacPolicyReader
{
    Task<(long Version, IReadOnlyCollection<Guid> RoleIds)> ReadVersionAndRolesAsync(Guid userId, CancellationToken cancellationToken);

    Task<long> ReadVersionAsync(CancellationToken cancellationToken);

    Task<RbacPolicyData> ReadPolicyAsync(CancellationToken cancellationToken);
}

public sealed record RbacPolicyData(
    long Version,
    IReadOnlyCollection<Guid> RoleIds,
    IReadOnlyCollection<RbacPolicySnapshot.PermissionData> Permissions,
    IReadOnlyCollection<RbacPolicySnapshot.GrantData> Grants);
