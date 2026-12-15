namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;

// Requests take ids as strings: a malformed id is a 400 validation error with the field name,
// not a model binding failure. Every field is nullable so that "missing" is reported the same way.

/// <summary>Create or fully replace a role.</summary>
public sealed record RoleRequest(string? Name, string? Description);

/// <summary>Create or fully replace a permission and its set of actions.</summary>
public sealed record PermissionRequest(string? Name, string? Description, string?[]? Actions);

/// <summary>Create or fully replace a grant. Missing or empty <c>actions</c>: every current and future action.</summary>
public sealed record GrantRequest(string? RoleId, string? PermissionId, string?[]? Actions);

/// <summary>Fully replace the roles of a user. An empty array removes every role.</summary>
public sealed record UserRolesRequest(string?[]? RoleIds);

public sealed record RoleResponse(Guid Id, string Name, string? Description, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public static RoleResponse From(Role role) => new(role.Id, role.Name, role.Description, role.CreatedAt, role.UpdatedAt);
}

public sealed record PermissionResponse(
    Guid Id, string Name, string? Description, IReadOnlyList<string> Actions, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public static PermissionResponse From(Permission permission) => new(
        permission.Id,
        permission.Name,
        permission.Description,
        permission.Actions.Select(a => a.Action).Order(StringComparer.Ordinal).ToList(),
        permission.CreatedAt,
        permission.UpdatedAt);
}

/// <summary><c>allActions: true</c> always comes with <c>actions: []</c>; otherwise <c>actions</c> is not empty.</summary>
public sealed record GrantResponse(
    Guid Id, Guid RoleId, Guid PermissionId, bool AllActions, IReadOnlyList<string> Actions, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public static GrantResponse From(RoleGrant grant) => new(
        grant.Id,
        grant.RoleId,
        grant.PermissionId,
        grant.AllActions,
        grant.AllActions ? [] : grant.Actions.Select(a => a.Action).Order(StringComparer.Ordinal).ToList(),
        grant.CreatedAt,
        grant.UpdatedAt);
}

/// <summary>Role ids of a user. No email, password, hash or profile fields.</summary>
public sealed record UserRolesResponse(Guid UserId, IReadOnlyList<Guid> RoleIds);
