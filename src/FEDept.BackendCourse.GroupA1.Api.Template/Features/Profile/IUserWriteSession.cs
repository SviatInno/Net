using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;

public enum SaveOutcome
{
    Saved,

    /// <summary>The unique email index rejected the change; it was rolled back, the transaction stays usable.</summary>
    EmailTaken,
}

/// <summary>
/// One transaction that changes a user. Lock order everywhere: the RBAC policy state (when needed),
/// the user row, the email change challenge, then login challenges. Disposing without
/// <see cref="CommitAsync"/> rolls everything back.
/// </summary>
public interface IUserWriteSession : IAsyncDisposable
{
    /// <summary>A tracked, locked user; changes are written by <see cref="SaveAsync"/>.</summary>
    Task<User?> LockUserAsync(Guid userId, CancellationToken cancellationToken);

    Task<EmailChangeChallenge?> LockOpenEmailChallengeAsync(Guid userId, CancellationToken cancellationToken);

    Task<EmailChangeChallenge?> LockEmailChallengeAsync(Guid challengeId, Guid userId, CancellationToken cancellationToken);

    Task<bool> IsEmailTakenAsync(string email, CancellationToken cancellationToken);

    /// <summary>Consumes every open login challenge of the user as <c>user_inactive</c>.</summary>
    Task ConsumeOpenLoginChallengesAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Removes the job that guards a new upload: the object is now referenced.</summary>
    Task ConfirmUploadAsync(Guid uploadJobId, CancellationToken cancellationToken);

    void Add(EmailChangeChallenge challenge);

    void Add(StorageCleanupJob job);

    /// <summary>Writes pending changes behind a savepoint; an email conflict undoes only them.</summary>
    Task<SaveOutcome> SaveAsync(CancellationToken cancellationToken);

    Task CommitAsync(CancellationToken cancellationToken);
}

public interface IUserWriteSessions
{
    Task<IUserWriteSession> BeginAsync(CancellationToken cancellationToken);
}
