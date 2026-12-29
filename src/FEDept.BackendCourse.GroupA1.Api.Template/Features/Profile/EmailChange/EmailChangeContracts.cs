using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;

public sealed record EmailChangeRequest(string? NewEmail);

public sealed record EmailChangeResendRequest(string? ChallengeId);

/// <summary>Exactly one variant: <c>challengeId</c> + <c>code</c> (OTP) or <c>token</c> (magic link).</summary>
public sealed record EmailChangeConfirmRequest(string? ChallengeId, string? Code, string? Token);

/// <summary>202 body. Never contains the secret or either email address.</summary>
public sealed record EmailChangePendingResponse(
    bool ConfirmationRequired, LoginChallengeMethod Method, Guid ChallengeId, int ExpiresInSeconds, int ResendAfterSeconds)
{
    public static EmailChangePendingResponse From(EmailChangeChallenge challenge) => new(
        true,
        challenge.Method,
        challenge.Id,
        (int)EmailChangeChallenge.Ttl.TotalSeconds,
        (int)EmailChangeChallenge.ResendCooldown.TotalSeconds);
}
