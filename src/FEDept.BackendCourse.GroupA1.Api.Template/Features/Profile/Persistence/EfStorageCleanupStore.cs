using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Persistence;

internal sealed class EfStorageCleanupStore(AppDbContext db) : IStorageCleanupStore
{
    public async Task AddAsync(StorageCleanupJob job, CancellationToken cancellationToken)
    {
        db.StorageCleanupJobs.Add(job);
        await db.SaveChangesAsync(cancellationToken);
        db.Entry(job).State = EntityState.Detached;
    }

    public Task CompleteAsync(Guid jobId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.StorageCleanupJobs
            .Where(j => j.Id == jobId && j.Status == StorageCleanupStatus.Queued)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, StorageCleanupStatus.Done).SetProperty(j => j.UpdatedAt, now), cancellationToken);

    public async Task<IStorageCleanupClaim?> ClaimNextDueAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var queued = StorageCleanupNames.ToName(StorageCleanupStatus.Queued);
        var job = (await db.StorageCleanupJobs
                .FromSql($"""
                    SELECT * FROM storage_cleanup_jobs
                    WHERE status = {queued} AND next_attempt_at <= {now}
                    ORDER BY next_attempt_at
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken))
            .SingleOrDefault();
        if (job is null)
        {
            await transaction.DisposeAsync();
            return null;
        }

        return new Claim(db, transaction, job);
    }

    private sealed class Claim(AppDbContext db, IDbContextTransaction transaction, StorageCleanupJob job) : IStorageCleanupClaim
    {
        public StorageCleanupJob Job => job;

        public Task<bool> IsKeyInUseAsync(CancellationToken cancellationToken) =>
            db.Users.AnyAsync(u => u.PhotoKey == job.ObjectKey, cancellationToken);

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            await transaction.DisposeAsync();
            db.ChangeTracker.Clear();
        }
    }
}
