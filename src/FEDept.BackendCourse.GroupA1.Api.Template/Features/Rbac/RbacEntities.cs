namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

/// <summary>
/// A named set of grants. Users get permissions only through roles.
/// <see cref="Name"/> is normalized (trimmed, lower case) and unique.
/// </summary>
public sealed class Role
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    /// <summary>At most 500 characters; an empty value is stored as <c>null</c>.</summary>
    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A protected resource type (for example <c>users</c>) with its set of allowed actions.</summary>
public sealed class Permission
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<PermissionAction> Actions { get; set; } = [];
}

/// <summary>One allowed action of a permission (for example <c>users@read</c>).</summary>
public sealed class PermissionAction
{
    public Guid PermissionId { get; set; }

    public required string Action { get; set; }
}

/// <summary>
/// Grants a permission to a role: either all current and future actions of the permission
/// (<see cref="AllActions"/>) or exactly the listed <see cref="Actions"/>.
/// At most one grant per role and permission pair.
/// </summary>
public sealed class RoleGrant
{
    public Guid Id { get; set; }

    public Guid RoleId { get; set; }

    public Guid PermissionId { get; set; }

    /// <summary><c>true</c> means every action of the permission; <see cref="Actions"/> is then empty.</summary>
    public bool AllActions { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<RoleGrantAction> Actions { get; set; } = [];
}

/// <summary>
/// An explicitly granted action. It references both the grant and the permission action, so an action
/// in use cannot be removed from the permission and must belong to the grant's own permission.
/// </summary>
public sealed class RoleGrantAction
{
    public Guid GrantId { get; set; }

    /// <summary>Always equal to the grant's <see cref="RoleGrant.PermissionId"/> (enforced by a composite key).</summary>
    public Guid PermissionId { get; set; }

    public required string Action { get; set; }
}

/// <summary>A role assigned to a user. A user may have zero, one or many roles.</summary>
public sealed class UserRole
{
    public Guid UserId { get; set; }

    public Guid RoleId { get; set; }
}

/// <summary>
/// The single row that versions the RBAC configuration. Every change of RBAC tables increments
/// <see cref="Version"/> in the same transaction; the server compares it with its policy snapshot.
/// </summary>
public sealed class RbacPolicyState
{
    public const int SingletonId = 1;

    public int Id { get; set; }

    public long Version { get; set; }
}
