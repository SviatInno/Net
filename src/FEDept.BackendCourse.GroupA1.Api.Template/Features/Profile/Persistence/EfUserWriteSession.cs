using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Persistence;

internal sealed class EfUserWriteSessions(AppDbContext db) : IUserWriteSessions
{
    public async Task<IUserWriteSession> BeginAsync(CancellationToken cancellationToken) =>
        new EfUserWriteSession(db, await db.Database.BeginTransactionAsync(cancellationToken));
}

internal sealed class EfUserWriteSession(AppDbContext db, IDbContextTransaction transaction) : IUserWriteSession
{
    private const string Savepoint = "before_save";

    public async Task<User?> LockUserAsync(Guid userId, CancellationToken cancellationToken) =>
        (await db.Users.FromSql($"SELECT * FROM users WHERE id = {userId} FOR UPDATE").ToListAsync(cancellationToken))
        .SingleOrDefault();

    public async Task<EmailChangeChallenge?> LockOpenEmailChallengeAsync(Guid userId, CancellationToken cancellationToken) =>
        (await db.EmailChangeChallenges
            .FromSql($"SELECT * FROM email_change_challenges WHERE user_id = {userId} AND consumed_at IS NULL FOR UPDATE")
            .ToListAsync(cancellationToken))
        .SingleOrDefault();

    public async Task<EmailChangeChallenge?> LockEmailChallengeAsync(Guid challengeId, Guid userId, CancellationToken cancellationToken) =>
        (await db.EmailChangeChallenges
            .FromSql($"SELECT * FROM email_change_challenges WHERE id = {challengeId} AND user_id = {userId} FOR UPDATE")
            .ToListAsync(cancellationToken))
        .SingleOrDefault();

    public Task<bool> IsEmailTakenAsync(string email, CancellationToken cancellationToken) =>
        db.Users.AnyAsync(u => u.Email == email, cancellationToken);

    public Task ConsumeOpenLoginChallengesAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.LoginChallenges
            .Where(c => c.UserId == userId && c.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.ConsumedAt, now)
                .SetProperty(c => c.ConsumedReason, LoginChallengeConsumedReason.UserInactive), cancellationToken);

    public Task ConfirmUploadAsync(Guid uploadJobId, CancellationToken cancellationToken) =>
        db.StorageCleanupJobs.Where(j => j.Id == uploadJobId).ExecuteDeleteAsync(cancellationToken);

    public void Add(EmailChangeChallenge challenge) => db.EmailChangeChallenges.Add(challenge);

    public void Add(StorageCleanupJob job) => db.StorageCleanupJobs.Add(job);

    public async Task<SaveOutcome> SaveAsync(CancellationToken cancellationToken)
    {
        await transaction.CreateSavepointAsync(Savepoint, cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return SaveOutcome.Saved;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: ProfileModelConfiguration.UserEmailUniqueIndex,
        })
        {
            await transaction.RollbackToSavepointAsync(Savepoint, cancellationToken);
            DiscardPendingChanges();
            return SaveOutcome.EmailTaken;
        }
    }

    public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        db.ChangeTracker.Clear();
    }

    private void DiscardPendingChanges()
    {
        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.State = EntityState.Detached;
                    break;
                case EntityState.Modified or EntityState.Deleted:
                    entry.CurrentValues.SetValues(entry.OriginalValues);
                    entry.State = EntityState.Unchanged;
                    break;
            }
        }
    }
}
