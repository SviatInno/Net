using System.Diagnostics;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;

public enum ProfileOutcome
{
    Ok,
    InvalidId,
    Forbidden,
    NotFound,
    Unavailable,
}

public readonly record struct ProfileResult<T>(ProfileOutcome Outcome, T? Value = default)
{
    public static implicit operator ProfileResult<T>(ProfileOutcome outcome) => new(outcome);
}

/// <param name="RequestId">For the audit log only.</param>
public sealed record ProfileRequest(Guid ActorUserId, string UserId, string RequestId);

/// <summary>
/// The read use cases. Order: format → owner or <c>users@read_any</c> → lookup → response.
/// Reads never change the user, the photo, tokens or RBAC.
/// </summary>
public sealed class UserProfileService(
    ProfileTarget target,
    IUserProfileRepository users,
    IPhotoStorage photos,
    UserProfileMapper mapper,
    ILogger<UserProfileService> logger)
{
    public const string ProfileOperation = "profile";
    public const string PhotoOperation = "photo";
    private const string ProfilePath = "/users/{userId}";
    private const string PhotoPath = "/users/{userId}/photo";

    public async Task<ProfileResult<UserProfileResponse>> GetProfileAsync(ProfileRequest request, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var admitted = await AdmitAsync(request, ProfileOperation, ProfilePath, cancellationToken);
        if (admitted.Scope is null)
        {
            return admitted.Denial;
        }

        var row = ProfileTarget.TryParseUserId(request.UserId, out var id) ? await users.FindProfileAsync(id, cancellationToken) : null;
        if (row is null)
        {
            Audit(request, ProfileOperation, admitted.Scope, "not_found", started);
            return ProfileOutcome.NotFound;
        }

        Audit(request, ProfileOperation, admitted.Scope, "ok", started);
        return new ProfileResult<UserProfileResponse>(ProfileOutcome.Ok, mapper.ToResponse(row));
    }

    /// <summary>On success the caller owns the returned photo and must dispose it.</summary>
    public async Task<ProfileResult<PhotoReadResult>> GetPhotoAsync(ProfileRequest request, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var admitted = await AdmitAsync(request, PhotoOperation, PhotoPath, cancellationToken);
        if (admitted.Scope is null)
        {
            return admitted.Denial;
        }

        var row = ProfileTarget.TryParseUserId(request.UserId, out var id) ? await users.FindPhotoAsync(id, cancellationToken) : null;
        if (row is null || !UserPhoto.IsVisible(row.Status, row.PhotoKey))
        {
            Audit(request, PhotoOperation, admitted.Scope, "not_found", started);
            return ProfileOutcome.NotFound;
        }

        var photo = await photos.ReadAsync(row.PhotoKey!, cancellationToken);
        switch (photo.Status)
        {
            case PhotoStorageStatus.Found:
                Audit(request, PhotoOperation, admitted.Scope, "ok", started);
                return new ProfileResult<PhotoReadResult>(ProfileOutcome.Ok, photo);
            case PhotoStorageStatus.NotFound:
                // The row points to an object that does not exist: an inconsistency, not "no photo".
                logger.PhotoObjectMissing(row.Id, request.RequestId);
                break;
            default:
                logger.Unavailable(PhotoOperation, "storage", request.ActorUserId, request.RequestId);
                break;
        }

        await photo.DisposeAsync();
        Audit(request, PhotoOperation, admitted.Scope, "unavailable", started);
        return ProfileOutcome.Unavailable;
    }

    private async Task<Admission> AdmitAsync(ProfileRequest request, string operation, string path, CancellationToken cancellationToken)
    {
        switch (await target.CheckAsync(request.ActorUserId, request.UserId, RbacCatalog.UserActions.ReadAny, cancellationToken))
        {
            case ProfileTargetAccess.Self:
                return new Admission("self", ProfileOutcome.Ok);
            case ProfileTargetAccess.Foreign:
                return new Admission("foreign", ProfileOutcome.Ok);
            case ProfileTargetAccess.Forbidden:
                logger.Denied(operation, path, $"{RbacCatalog.Permissions.Users}@{RbacCatalog.UserActions.ReadAny}", request.ActorUserId, request.RequestId);
                return new Admission(null, ProfileOutcome.Forbidden);
            case ProfileTargetAccess.Unavailable:
                logger.Unavailable(operation, "rbac", request.ActorUserId, request.RequestId);
                return new Admission(null, ProfileOutcome.Unavailable);
            default:
                return new Admission(null, ProfileOutcome.InvalidId);
        }
    }

    /// <summary>Own successful reads are not audited; foreign reads and every 404 are.</summary>
    private void Audit(ProfileRequest request, string operation, string scope, string result, long started)
    {
        if (scope == "self" && result == "ok")
        {
            return;
        }

        var durationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        logger.Read(operation, scope, request.ActorUserId, request.UserId, result, durationMs, request.RequestId);
    }

    /// <param name="Scope"><c>self</c> or <c>foreign</c> when admitted; <c>null</c> with the <paramref name="Denial"/> otherwise.</param>
    private readonly record struct Admission(string? Scope, ProfileOutcome Denial);
}
