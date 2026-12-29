namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;

public enum StorageCleanupReason
{
    PhotoReplaced,
    PhotoCleared,

    /// <summary>An uploaded object not yet referenced by a user; deleted unless confirmed within an hour.</summary>
    UploadUnconfirmed,
}

public enum StorageCleanupStatus
{
    Queued,
    Done,
    Failed,
}

/// <summary>
/// A storage object to delete. The key is kept only here, for the worker; logs use the job id.
/// Up to <see cref="MaxAttempts"/> attempts one <see cref="RetryDelay"/> apart; <c>not_found</c> counts as done.
/// </summary>
public sealed class StorageCleanupJob
{
    public const int MaxAttempts = 5;
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan UnconfirmedUploadAge = TimeSpan.FromHours(1);

    public Guid Id { get; set; }

    public required string ObjectKey { get; set; }

    public StorageCleanupReason Reason { get; set; }

    public StorageCleanupStatus Status { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public static StorageCleanupJob Queue(string objectKey, StorageCleanupReason reason, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        ObjectKey = objectKey,
        Reason = reason,
        Status = StorageCleanupStatus.Queued,
        NextAttemptAt = reason == StorageCleanupReason.UploadUnconfirmed ? now + UnconfirmedUploadAge : now,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public void Complete(DateTimeOffset now)
    {
        Status = StorageCleanupStatus.Done;
        UpdatedAt = now;
    }

    /// <summary>Schedules the next attempt, or fails the job after the last one.</summary>
    public void RecordFailure(DateTimeOffset now)
    {
        Attempts++;
        UpdatedAt = now;
        if (Attempts >= MaxAttempts)
        {
            Status = StorageCleanupStatus.Failed;
        }
        else
        {
            NextAttemptAt = now + RetryDelay;
        }
    }
}

public static class StorageCleanupNames
{
    public static string ToName(StorageCleanupReason reason) => reason switch
    {
        StorageCleanupReason.PhotoReplaced => "photo_replaced",
        StorageCleanupReason.PhotoCleared => "photo_cleared",
        StorageCleanupReason.UploadUnconfirmed => "upload_unconfirmed",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    public static string ToName(StorageCleanupStatus status) => status switch
    {
        StorageCleanupStatus.Queued => "queued",
        StorageCleanupStatus.Done => "done",
        StorageCleanupStatus.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static StorageCleanupReason ReasonFromName(string name) =>
        Enum.GetValues<StorageCleanupReason>().Single(r => ToName(r) == name);

    public static StorageCleanupStatus StatusFromName(string name) =>
        Enum.GetValues<StorageCleanupStatus>().Single(s => ToName(s) == name);
}
