using FEDept.BackendCourse.GroupA1.Api.Template.Data;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

/// <summary>
/// RBAC administration: roles, permissions, grants and user roles. Every change runs through
/// <see cref="RbacPolicyChanges"/> (lock, change, last-manager check, version + 1, commit, audit).
/// Validation happens first (400), then existence (404), then usage and uniqueness (409).
/// The caller has already passed <c>rbac@manage</c>.
/// </summary>
public sealed partial class RbacAdminService(AppDbContext db, RbacPolicyChanges changes, TimeProvider time)
{
    private static AdminOperation Operation(Guid actor, string name, string entityType, Guid? entityId = null) =>
        new(actor, name, entityType, entityId?.ToString());

    /// <summary>For a malformed path id the operation is logged with the raw value cut to a safe length.</summary>
    private static AdminOperation Operation(Guid actor, string name, string entityType, string? rawId) =>
        new(actor, name, entityType, rawId is null ? null : rawId.Length <= 36 ? rawId : rawId[..36]);
}
