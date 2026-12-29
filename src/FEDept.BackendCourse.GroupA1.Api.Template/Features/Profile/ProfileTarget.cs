using System.Text.RegularExpressions;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;

public enum ProfileTargetAccess
{
    Self,
    Foreign,
    InvalidId,
    Forbidden,
    Unavailable,
}

/// <summary>
/// Decides whether the actor may look up the requested user. The base right (<c>users@read</c> or
/// <c>users@update</c>) is already checked by the endpoint; a foreign id additionally needs the
/// matching <c>*_any</c> action. Nothing here touches the target row.
/// </summary>
public sealed partial class ProfileTarget(AccessControl accessControl)
{
    public async Task<ProfileTargetAccess> CheckAsync(Guid actorUserId, string userId, string anyAction, CancellationToken cancellationToken)
    {
        if (!IsValidFormat(userId))
        {
            return ProfileTargetAccess.InvalidId;
        }

        if (IsSelf(actorUserId, userId))
        {
            return ProfileTargetAccess.Self;
        }

        return await AuthorizeAsync(actorUserId, anyAction, cancellationToken) switch
        {
            AccessDecision.Allowed => ProfileTargetAccess.Foreign,
            AccessDecision.Denied => ProfileTargetAccess.Forbidden,
            _ => ProfileTargetAccess.Unavailable,
        };
    }

    public Task<AccessDecision> AuthorizeAsync(Guid actorUserId, string action, CancellationToken cancellationToken) =>
        accessControl.AuthorizeAsync(actorUserId, RbacCatalog.Permissions.Users, action, cancellationToken);

    public static bool IsValidFormat(string? userId) => userId is not null && FormatPattern().IsMatch(userId);

    /// <summary>Compared as given, without case or format conversion.</summary>
    public static bool IsSelf(Guid actorUserId, string userId) =>
        string.Equals(actorUserId.ToString(), userId, StringComparison.Ordinal);

    /// <summary>Only the canonical form of an id can match a user; any other valid value is simply not found.</summary>
    public static bool TryParseUserId(string userId, out Guid id) =>
        Guid.TryParse(userId, out id) && id.ToString() == userId;

    [GeneratedRegex("^[A-Za-z0-9_-]{1,128}$")]
    private static partial Regex FormatPattern();
}
