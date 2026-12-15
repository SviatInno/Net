using System.Collections.Frozen;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

/// <summary>
/// Immutable, validated copy of the RBAC policy at one <see cref="Version"/>: the actions of every
/// permission and the grants of every role. User role assignments are not part of it; they are read
/// per request together with the current version.
/// </summary>
public sealed class RbacPolicySnapshot
{
    private readonly FrozenDictionary<string, FrozenSet<string>> _permissionActions;
    private readonly FrozenDictionary<Guid, FrozenDictionary<string, Grant>> _roleGrants;

    private RbacPolicySnapshot(
        long version,
        FrozenDictionary<string, FrozenSet<string>> permissionActions,
        FrozenDictionary<Guid, FrozenDictionary<string, Grant>> roleGrants)
    {
        Version = version;
        _permissionActions = permissionActions;
        _roleGrants = roleGrants;
    }

    public long Version { get; }

    /// <summary>
    /// <c>true</c> when at least one of <paramref name="roleIds"/> has a grant of
    /// <paramref name="permission"/> that covers <paramref name="action"/>. An all-actions grant
    /// covers only actions the permission currently has; an unknown permission or action is denied.
    /// </summary>
    public bool Allows(IReadOnlyCollection<Guid> roleIds, string permission, string action)
    {
        if (!_permissionActions.TryGetValue(permission, out var actions) || !actions.Contains(action))
        {
            return false;
        }

        foreach (var roleId in roleIds)
        {
            if (_roleGrants.TryGetValue(roleId, out var grants)
                && grants.TryGetValue(permission, out var grant)
                && (grant.AllActions || grant.Actions.Contains(action)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Builds a snapshot and checks every link; any inconsistency is an error, never a grant.</summary>
    /// <exception cref="RbacPolicyInvalidException">The data is inconsistent.</exception>
    public static RbacPolicySnapshot Create(
        long version,
        IEnumerable<Guid> roleIds,
        IEnumerable<PermissionData> permissions,
        IEnumerable<GrantData> grants)
    {
        var roles = roleIds.ToHashSet();
        var permissionsById = new Dictionary<Guid, (string Name, FrozenSet<string> Actions)>();
        foreach (var permission in permissions)
        {
            if (!permissionsById.TryAdd(permission.Id, (permission.Name, permission.Actions.ToFrozenSet(StringComparer.Ordinal))))
            {
                throw new RbacPolicyInvalidException("duplicate_permission");
            }
        }

        if (permissionsById.Values.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != permissionsById.Count)
        {
            throw new RbacPolicyInvalidException("duplicate_permission_name");
        }

        var roleGrants = new Dictionary<Guid, Dictionary<string, Grant>>();
        foreach (var grant in grants)
        {
            if (!roles.Contains(grant.RoleId))
            {
                throw new RbacPolicyInvalidException("grant_unknown_role");
            }

            if (!permissionsById.TryGetValue(grant.PermissionId, out var permission))
            {
                throw new RbacPolicyInvalidException("grant_unknown_permission");
            }

            var actions = grant.Actions.ToFrozenSet(StringComparer.Ordinal);
            if (grant.AllActions ? actions.Count != 0 : actions.Count == 0)
            {
                throw new RbacPolicyInvalidException("grant_actions_mismatch");
            }

            if (!actions.IsSubsetOf(permission.Actions))
            {
                throw new RbacPolicyInvalidException("grant_unknown_action");
            }

            var byPermission = roleGrants.TryGetValue(grant.RoleId, out var existing)
                ? existing
                : roleGrants[grant.RoleId] = new Dictionary<string, Grant>(StringComparer.Ordinal);
            if (!byPermission.TryAdd(permission.Name, new Grant(grant.AllActions, actions)))
            {
                throw new RbacPolicyInvalidException("duplicate_grant");
            }
        }

        return new RbacPolicySnapshot(
            version,
            permissionsById.Values.ToFrozenDictionary(p => p.Name, p => p.Actions, StringComparer.Ordinal),
            roleGrants.ToFrozenDictionary(r => r.Key, r => r.Value.ToFrozenDictionary(StringComparer.Ordinal)));
    }

    public sealed record PermissionData(Guid Id, string Name, IReadOnlyCollection<string> Actions);

    public sealed record GrantData(Guid RoleId, Guid PermissionId, bool AllActions, IReadOnlyCollection<string> Actions);

    private sealed record Grant(bool AllActions, FrozenSet<string> Actions);
}

/// <summary>The stored policy cannot be turned into a snapshot. <see cref="Exception.Message"/> is a short reason code.</summary>
public sealed class RbacPolicyInvalidException(string reason) : Exception(reason);
