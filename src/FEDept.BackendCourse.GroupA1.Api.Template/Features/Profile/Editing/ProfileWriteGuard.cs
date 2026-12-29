using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Editing;

/// <summary>
/// Admission to change a user, shared by PATCH and the photo operations. <c>users@update</c> is
/// checked by the endpoint; a foreign id also needs <c>users@update_any</c>. Both happen before the
/// target is looked up, so 404 is reachable only after access is granted.
/// </summary>
public sealed class ProfileWriteGuard(ProfileTarget target)
{
    public async Task<ApiResult<Guid>> AdmitAsync(Guid actorUserId, string userId, CancellationToken cancellationToken) =>
        await target.CheckAsync(actorUserId, userId, RbacCatalog.UserActions.UpdateAny, cancellationToken) switch
        {
            ProfileTargetAccess.InvalidId => ApiProblem.Validation("userId", "userId must be 1 to 128 characters: letters, digits, '_' or '-'."),
            ProfileTargetAccess.Forbidden => ApiProblem.Forbidden(),
            ProfileTargetAccess.Unavailable => ApiProblem.Unavailable(),
            _ => ProfileTarget.TryParseUserId(userId, out var id) ? id : ApiProblem.NotFound(),
        };

    /// <summary><c>users@update_any</c> regardless of the target (direct email and status changes).</summary>
    public async Task<ApiProblem?> RequireUpdateAnyAsync(Guid actorUserId, CancellationToken cancellationToken) =>
        await target.AuthorizeAsync(actorUserId, RbacCatalog.UserActions.UpdateAny, cancellationToken) switch
        {
            AccessDecision.Allowed => null,
            AccessDecision.Denied => ApiProblem.Forbidden(),
            _ => ApiProblem.Unavailable(),
        };

    public static ApiProblem NotEditable() =>
        ApiProblem.Conflict("user_state", "The user cannot be changed in the current state.");
}
