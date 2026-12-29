using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;

public sealed class StorageCleanupOptions
{
    public const string EnabledKey = "STORAGE_CLEANUP_ENABLED";
    public const string IntervalSecondsKey = "STORAGE_CLEANUP_INTERVAL_SECONDS";

    public bool Enabled { get; set; } = true;

    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(15);

    internal static void Bind(StorageCleanupOptions options, IConfiguration configuration)
    {
        if (bool.TryParse(configuration[EnabledKey], out var enabled))
        {
            options.Enabled = enabled;
        }

        if (int.TryParse(configuration[IntervalSecondsKey], out var seconds) && seconds > 0)
        {
            options.Interval = TimeSpan.FromSeconds(seconds);
        }
    }
}

/// <summary>
/// Deletes queued objects. A key still referenced by a user is never deleted; <c>not_found</c> counts
/// as success; an unavailable storage is retried a minute later, up to five attempts.
/// </summary>
public sealed class StorageCleanupWorker(
    IStorageCleanupStore store, IPhotoStorage storage, TimeProvider time, ILogger<StorageCleanupWorker> logger)
{
    /// <returns>How many jobs were processed.</returns>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var processed = 0;
        while (await store.ClaimNextDueAsync(time.GetUtcNow(), cancellationToken) is { } claim)
        {
            await using (claim)
            {
                await ProcessAsync(claim, cancellationToken);
                await claim.CommitAsync(cancellationToken);
            }

            processed++;
        }

        return processed;
    }

    private async Task ProcessAsync(IStorageCleanupClaim claim, CancellationToken cancellationToken)
    {
        var job = claim.Job;
        var reason = StorageCleanupNames.ToName(job.Reason);
        var now = time.GetUtcNow();
        if (await claim.IsKeyInUseAsync(cancellationToken))
        {
            job.Complete(now);
            logger.Completed(job.Id, reason, "in_use");
            return;
        }

        var status = await storage.DeleteAsync(job.ObjectKey, cancellationToken);
        if (status != PhotoStorageStatus.Unavailable)
        {
            job.Complete(now);
            logger.Completed(job.Id, reason, status == PhotoStorageStatus.Found ? "deleted" : "not_found");
            return;
        }

        job.RecordFailure(now);
        if (job.Status == StorageCleanupStatus.Failed)
        {
            logger.Failed(job.Id, reason, job.Attempts);
        }
        else
        {
            logger.Retrying(job.Id, reason, job.Attempts);
        }
    }
}

internal sealed class StorageCleanupHostedService(
    IServiceScopeFactory scopes, IOptions<StorageCleanupOptions> options, ILogger<StorageCleanupHostedService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.Interval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<StorageCleanupWorker>().RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.PassFailed(exception.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>Jobs are logged by id and reason; the object key stays in the database.</summary>
internal static partial class StorageCleanupLog
{
    [LoggerMessage(EventId = 5400, Level = LogLevel.Information, Message = "Storage cleanup queued: job {JobId}, reason {Reason}")]
    public static partial void Queued(this ILogger logger, Guid jobId, string reason);

    [LoggerMessage(EventId = 5401, Level = LogLevel.Information, Message = "Storage cleanup done: job {JobId}, reason {Reason}, result {Result}")]
    public static partial void Completed(this ILogger logger, Guid jobId, string reason, string result);

    [LoggerMessage(EventId = 5402, Level = LogLevel.Warning, Message = "Storage cleanup retry: job {JobId}, reason {Reason}, attempt {Attempt}")]
    public static partial void Retrying(this ILogger logger, Guid jobId, string reason, int attempt);

    [LoggerMessage(EventId = 5403, Level = LogLevel.Error, Message = "Storage cleanup failed: job {JobId}, reason {Reason}, attempts {Attempts}")]
    public static partial void Failed(this ILogger logger, Guid jobId, string reason, int attempts);

    [LoggerMessage(EventId = 5404, Level = LogLevel.Error, Message = "Storage cleanup pass failed ({ExceptionType})")]
    public static partial void PassFailed(this ILogger logger, string exceptionType);
}
