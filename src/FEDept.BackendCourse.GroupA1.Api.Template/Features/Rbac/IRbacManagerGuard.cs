namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

/// <summary>
/// The shared access-management invariant: at least one <c>active</c> user holds <c>rbac@manage</c>.
/// Changes that could break it (role assignments, blocking, deleting a user) take the same lock first,
/// so they are serialized. Both calls work inside the caller's transaction.
/// </summary>
public interface IRbacManagerGuard
{
    /// <summary>Locks the RBAC policy state row until the transaction ends.</summary>
    Task LockAsync(CancellationToken cancellationToken);

    /// <summary>Evaluated on the transaction's current, uncommitted state.</summary>
    Task<bool> HasActiveManagerAsync(CancellationToken cancellationToken);
}
