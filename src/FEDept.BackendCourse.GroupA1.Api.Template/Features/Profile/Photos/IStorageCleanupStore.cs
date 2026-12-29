namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;

/// <summary>Persistence of <see cref="StorageCleanupJob"/>s outside a user transaction.</summary>
public interface IStorageCleanupStore
{
    /// <summary>Saves and commits the job at once.</summary>
    Task AddAsync(StorageCleanupJob job, CancellationToken cancellationToken);

    Task CompleteAsync(Guid jobId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Locks the next due queued job (skipping ones other workers hold), or returns <c>null</c>.</summary>
    Task<IStorageCleanupClaim?> ClaimNextDueAsync(DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>A claimed job; its changes are saved by <see cref="CommitAsync"/>.</summary>
public interface IStorageCleanupClaim : IAsyncDisposable
{
    StorageCleanupJob Job { get; }

    /// <summary>Whether a user still references the key: such an object is never deleted.</summary>
    Task<bool> IsKeyInUseAsync(CancellationToken cancellationToken);

    Task CommitAsync(CancellationToken cancellationToken);
}
