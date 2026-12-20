using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

public enum AccessDecision
{
    Allowed,

    /// <summary>No role of the user covers the permission and action: 403.</summary>
    Denied,

    /// <summary>The current policy could not be read or is inconsistent: 503, never a fallback to an old snapshot.</summary>
    Unavailable,
}

/// <summary>
/// <c>authorize(userId, permission, action)</c>. <paramref name="userId"/> must come from the verified
/// access token; <c>permission</c> and <c>action</c> are fixed by the protected endpoint. Roles are
/// never taken from the token. Every check compares the snapshot with the database version, so a
/// policy change applies to the next request without a restart or a new token.
/// </summary>
public sealed class AccessControl(IRbacPolicyReader policy, RbacPolicyStore store, ILogger<AccessControl> logger)
{
    public async Task<AccessDecision> AuthorizeAsync(Guid userId, string permission, string action, CancellationToken cancellationToken)
    {
        try
        {
            var (version, roleIds) = await policy.ReadVersionAndRolesAsync(userId, cancellationToken);
            var snapshot = await store.GetAsync(version, cancellationToken);
            // Names are compared as stored (normalized lower case); anything else is simply not found.
            return snapshot.Allows(roleIds, permission, action) ? AccessDecision.Allowed : AccessDecision.Denied;
        }
        catch (RbacPolicyInvalidException exception)
        {
            logger.PolicyUnavailable(exception.Message);
            return AccessDecision.Unavailable;
        }
        catch (Exception exception) when (DatabaseUnavailableExceptionHandler.IsDatabaseUnavailable(exception))
        {
            logger.PolicyUnavailable(exception.GetType().Name);
            return AccessDecision.Unavailable;
        }
    }
}
