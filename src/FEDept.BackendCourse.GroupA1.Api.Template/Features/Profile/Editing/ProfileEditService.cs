using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Editing;

/// <summary>
/// PATCH /users/{userId}: display name for the owner; email and status also need <c>users@update_any</c>.
/// One transaction, one UPDATE of the sent fields; the unique email index decides concurrent changes.
/// </summary>
public sealed class ProfileEditService(
    ProfileWriteGuard guard,
    IUserWriteSessions sessions,
    IRbacManagerGuard managers,
    UserProfileMapper mapper,
    TimeProvider time,
    ILogger<ProfileEditService> logger)
{
    public async Task<ApiResult<UserProfileResponse>> PatchAsync(
        Guid actorUserId, string userId, ProfilePatch patch, CancellationToken cancellationToken)
    {
        var fields = string.Join(",", patch.FieldNames);
        var admitted = await guard.AdmitAsync(actorUserId, userId, cancellationToken);
        var problem = admitted.Problem;
        if (problem is null && patch.NeedsUpdateAny)
        {
            problem = await guard.RequireUpdateAnyAsync(actorUserId, cancellationToken);
        }

        if (problem is not null)
        {
            logger.Rejected(actorUserId, userId, fields, problem.Code);
            return problem;
        }

        var result = await ApplyAsync(actorUserId, admitted.Value, patch, cancellationToken);
        if (result.Problem is { } rejected)
        {
            logger.Rejected(actorUserId, userId, fields, rejected.Code);
        }

        return result;
    }

    private async Task<ApiResult<UserProfileResponse>> ApplyAsync(
        Guid actorUserId, Guid targetId, ProfilePatch patch, CancellationToken cancellationToken)
    {
        await using var session = await sessions.BeginAsync(cancellationToken);
        var blocking = patch.Status == UserStatus.Blocked;
        if (blocking)
        {
            await managers.LockAsync(cancellationToken);
        }

        if (await session.LockUserAsync(targetId, cancellationToken) is not { } user)
        {
            return ApiProblem.NotFound();
        }

        if (!user.CanBeEdited())
        {
            return ProfileWriteGuard.NotEditable();
        }

        var previousStatus = user.Status;
        var changed = new List<string>();
        if (patch.HasDisplayName && user.DisplayName != patch.DisplayName)
        {
            user.DisplayName = patch.DisplayName;
            changed.Add(ProfilePatch.DisplayNameField);
        }

        if (patch.Email is { } email && email != user.Email)
        {
            if (await session.IsEmailTakenAsync(email, cancellationToken))
            {
                return EmailTaken();
            }

            user.Email = email;
            changed.Add(ProfilePatch.EmailField);
        }

        if (patch.Status is { } status && status != user.Status)
        {
            user.Status = status;
            changed.Add(ProfilePatch.StatusField);
        }

        if (changed.Count == 0)
        {
            logger.Changed(actorUserId, targetId, string.Join(",", patch.FieldNames), "unchanged");
            return mapper.ToResponse(user);
        }

        var now = time.GetUtcNow();
        user.UpdatedAt = now;
        var nowBlocked = previousStatus == UserStatus.Active && user.Status == UserStatus.Blocked;
        if (changed.Contains(ProfilePatch.EmailField) || nowBlocked)
        {
            var reason = changed.Contains(ProfilePatch.EmailField) ? EmailChangeConsumedReason.AdminOverride : EmailChangeConsumedReason.UserInactive;
            (await session.LockOpenEmailChallengeAsync(targetId, cancellationToken))?.Consume(reason, now);
        }

        if (nowBlocked)
        {
            await session.ConsumeOpenLoginChallengesAsync(targetId, now, cancellationToken);
        }

        if (await session.SaveAsync(cancellationToken) == SaveOutcome.EmailTaken)
        {
            logger.EmailConflict("patch", targetId);
            return EmailTaken();
        }

        if (nowBlocked && !await managers.HasActiveManagerAsync(cancellationToken))
        {
            return LastManager();
        }

        await session.CommitAsync(cancellationToken);
        logger.Changed(actorUserId, targetId, string.Join(",", changed), "changed");
        if (previousStatus != user.Status)
        {
            logger.StatusChanged(actorUserId, targetId, UserStatusNames.ToName(previousStatus), UserStatusNames.ToName(user.Status));
        }

        return mapper.ToResponse(user);
    }

    private static ApiProblem EmailTaken() => ApiProblem.Conflict("email_taken", "The email is already used by another account.");

    private static ApiProblem LastManager() =>
        ApiProblem.Conflict("last_rbac_manager", "The change would leave no active user with rbac@manage.");
}

