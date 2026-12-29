using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Editing;
using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;

/// <summary>
/// Replaces or clears a profile photo. The new object is written under a fresh key before the
/// database changes; old objects are deleted by cleanup jobs created in the same transaction.
/// </summary>
public sealed class PhotoEditService(
    ProfileWriteGuard guard,
    IPhotoProcessor processor,
    IPhotoStorage storage,
    IStorageCleanupStore cleanup,
    IUserProfileRepository users,
    IUserWriteSessions sessions,
    UserProfileMapper mapper,
    TimeProvider time,
    ILogger<PhotoEditService> logger)
{
    /// <param name="readUpload">Reads the request body; called only after access to the target is granted.</param>
    public async Task<ApiResult<UserProfileResponse>> UploadAsync(
        Guid actorUserId,
        string userId,
        Func<CancellationToken, Task<ApiResult<UploadedPhoto>>> readUpload,
        CancellationToken cancellationToken)
    {
        var admitted = await guard.AdmitAsync(actorUserId, userId, cancellationToken);
        if (admitted.Problem is { } denied)
        {
            return Reject(actorUserId, userId, "upload", denied);
        }

        var upload = await readUpload(cancellationToken);
        if (upload.Problem is { } invalidUpload)
        {
            return Reject(actorUserId, userId, "upload", invalidUpload);
        }

        var photo = processor.Normalize(upload.Value!.Content, upload.Value.ContentType);
        if (photo.Problem is { } invalidPhoto)
        {
            return Reject(actorUserId, userId, "upload", invalidPhoto);
        }

        var targetId = admitted.Value;
        if (await CheckEditableAsync(targetId, cancellationToken) is { } notEditable)
        {
            return Reject(actorUserId, userId, "upload", notEditable);
        }

        // Recorded first: if anything below fails, the object is removed within an hour at the latest.
        var key = PhotoKeys.New();
        var guardJob = StorageCleanupJob.Queue(key, StorageCleanupReason.UploadUnconfirmed, time.GetUtcNow());
        await cleanup.AddAsync(guardJob, cancellationToken);
        if (!await storage.WriteAsync(key, photo.Value!, cancellationToken))
        {
            return Reject(actorUserId, userId, "upload", ApiProblem.Unavailable("The photo could not be stored. Try again."));
        }

        try
        {
            var result = await SwitchPhotoAsync(targetId, key, guardJob.Id, cancellationToken);
            if (result.Problem is { } rejected)
            {
                await DiscardUploadAsync(key, guardJob.Id);
                return Reject(actorUserId, userId, "upload", rejected);
            }

            logger.PhotoChanged(actorUserId, targetId, "uploaded");
            return result;
        }
        catch
        {
            await DiscardUploadAsync(key, guardJob.Id);
            throw;
        }
    }

    /// <returns><c>true</c> when a photo was removed, <c>false</c> when there was none.</returns>
    public async Task<ApiResult<bool>> ClearAsync(Guid actorUserId, string userId, CancellationToken cancellationToken)
    {
        var admitted = await guard.AdmitAsync(actorUserId, userId, cancellationToken);
        if (admitted.Problem is { } denied)
        {
            return Reject(actorUserId, userId, "clear", denied);
        }

        await using var session = await sessions.BeginAsync(cancellationToken);
        if (await LockEditableAsync(session, admitted.Value, cancellationToken) is not { } user)
        {
            return Reject(actorUserId, userId, "clear", await NotEditableOrMissingAsync(admitted.Value, cancellationToken));
        }

        if (user.PhotoKey is not { } oldKey)
        {
            return false;
        }

        var now = time.GetUtcNow();
        var job = StorageCleanupJob.Queue(oldKey, StorageCleanupReason.PhotoCleared, now);
        session.Add(job);
        user.PhotoKey = null;
        user.UpdatedAt = now;
        await session.SaveAsync(cancellationToken);
        await session.CommitAsync(cancellationToken);
        logger.PhotoChanged(actorUserId, user.Id, "cleared");
        logger.Queued(job.Id, StorageCleanupNames.ToName(job.Reason));
        return true;
    }

    private async Task<ApiResult<UserProfileResponse>> SwitchPhotoAsync(Guid targetId, string key, Guid guardJobId, CancellationToken cancellationToken)
    {
        await using var session = await sessions.BeginAsync(cancellationToken);
        if (await LockEditableAsync(session, targetId, cancellationToken) is not { } user)
        {
            return await NotEditableOrMissingAsync(targetId, cancellationToken);
        }

        var now = time.GetUtcNow();
        StorageCleanupJob? replaced = null;
        if (user.PhotoKey is { } oldKey)
        {
            replaced = StorageCleanupJob.Queue(oldKey, StorageCleanupReason.PhotoReplaced, now);
            session.Add(replaced);
        }

        user.PhotoKey = key;
        user.UpdatedAt = now;
        await session.ConfirmUploadAsync(guardJobId, cancellationToken);
        await session.SaveAsync(cancellationToken);
        await session.CommitAsync(cancellationToken);
        if (replaced is not null)
        {
            logger.Queued(replaced.Id, StorageCleanupNames.ToName(replaced.Reason));
        }

        return mapper.ToResponse(user);
    }

    private static async Task<User?> LockEditableAsync(IUserWriteSession session, Guid userId, CancellationToken cancellationToken) =>
        await session.LockUserAsync(userId, cancellationToken) is { } user && user.CanBeEdited() ? user : null;

    private async Task<ApiProblem?> CheckEditableAsync(Guid userId, CancellationToken cancellationToken) =>
        await users.FindPhotoAsync(userId, cancellationToken) switch
        {
            null => ApiProblem.NotFound(),
            { Status: var status } when !User.CanBeEdited(status) => ProfileWriteGuard.NotEditable(),
            _ => null,
        };

    private async Task<ApiProblem> NotEditableOrMissingAsync(Guid userId, CancellationToken cancellationToken) =>
        await CheckEditableAsync(userId, cancellationToken) ?? ProfileWriteGuard.NotEditable();

    /// <summary>Best effort; the guard job removes the object later if this fails.</summary>
    private async Task DiscardUploadAsync(string key, Guid guardJobId)
    {
        if (await storage.DeleteAsync(key, CancellationToken.None) != PhotoStorageStatus.Unavailable)
        {
            await cleanup.CompleteAsync(guardJobId, time.GetUtcNow(), CancellationToken.None);
        }
    }

    private ApiProblem Reject(Guid actorUserId, string userId, string operation, ApiProblem problem)
    {
        logger.PhotoRejected(actorUserId, userId, operation, problem.Code);
        return problem;
    }
}

internal static partial class PhotoEditLog
{
    [LoggerMessage(EventId = 5300, Level = LogLevel.Information, Message = "Profile photo {Result}: {ActorUserId} on {TargetUserId}")]
    public static partial void PhotoChanged(this ILogger logger, Guid actorUserId, Guid targetUserId, string result);

    [LoggerMessage(EventId = 5301, Level = LogLevel.Warning,
        Message = "Profile photo {Operation} rejected: {ActorUserId} on {TargetUserId}, code {Code}")]
    public static partial void PhotoRejected(this ILogger logger, Guid actorUserId, string targetUserId, string operation, string code);
}
