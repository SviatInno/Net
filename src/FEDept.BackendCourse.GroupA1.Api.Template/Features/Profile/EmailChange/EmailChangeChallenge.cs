using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;

public enum EmailChangeConsumedReason
{
    Confirmed,
    AttemptsExhausted,
    Replaced,
    UserInactive,
    AdminOverride,
    EmailConflict,
}

/// <summary>
/// A pending change of a user's email, confirmed by a code or link sent to the new address. Only the
/// HMAC of the secret is stored. A user has at most one unconsumed challenge (partial unique index).
/// Lock order: the user row first, then the challenge.
/// </summary>
public sealed class EmailChangeChallenge
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
    public const int MaxCodeAttempts = 5;

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public LoginChallengeMethod Method { get; set; }

    /// <summary>Normalized; applied to the user on confirmation.</summary>
    public required string NewEmail { get; set; }

    public required byte[] SecretHash { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastSentAt { get; set; }

    public DateTimeOffset? ConsumedAt { get; set; }

    public EmailChangeConsumedReason? ConsumedReason { get; set; }

    public DateTimeOffset ExpiresAt => LastSentAt + Ttl;

    public DateTimeOffset ResendAllowedAt => LastSentAt + ResendCooldown;

    public static EmailChangeChallenge Create(
        Guid userId, LoginChallengeMethod method, string newEmail, byte[] secretHash, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        UserId = userId,
        Method = method,
        NewEmail = newEmail,
        SecretHash = secretHash,
        CreatedAt = now,
        LastSentAt = now,
    };

    public void Reissue(byte[] secretHash, DateTimeOffset now)
    {
        SecretHash = secretHash;
        LastSentAt = now;
        Attempts = 0;
    }

    public void Consume(EmailChangeConsumedReason reason, DateTimeOffset now)
    {
        ConsumedAt = now;
        ConsumedReason = reason;
    }

    /// <summary>Counts a wrong code; returns <c>true</c> when it was the last allowed one.</summary>
    public bool RecordWrongCode(DateTimeOffset now)
    {
        Attempts++;
        if (Attempts < MaxCodeAttempts)
        {
            return false;
        }

        Consume(EmailChangeConsumedReason.AttemptsExhausted, now);
        return true;
    }
}

public static class EmailChangeConsumedReasons
{
    public static string ToName(EmailChangeConsumedReason reason) => reason switch
    {
        EmailChangeConsumedReason.Confirmed => "confirmed",
        EmailChangeConsumedReason.AttemptsExhausted => "attempts_exhausted",
        EmailChangeConsumedReason.Replaced => "replaced",
        EmailChangeConsumedReason.UserInactive => "user_inactive",
        EmailChangeConsumedReason.AdminOverride => "admin_override",
        EmailChangeConsumedReason.EmailConflict => "email_conflict",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    public static EmailChangeConsumedReason FromName(string name) =>
        Enum.GetValues<EmailChangeConsumedReason>().Single(r => ToName(r) == name);
}
