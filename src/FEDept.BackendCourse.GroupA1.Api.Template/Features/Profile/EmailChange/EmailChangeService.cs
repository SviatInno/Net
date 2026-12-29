using FEDept.BackendCourse.GroupA1.Api.Template.Email;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;

/// <summary>
/// Self-service email change: start (or replace) a challenge, resend it, confirm it with the same
/// session. Every step locks the user row, then the challenge. Emails go out only after commit.
/// </summary>
public sealed class EmailChangeService(
    IUserWriteSessions sessions,
    EmailChangeSecrets secrets,
    EmailChangeSendLimiter sendLimiter,
    IEmailSender emailSender,
    UserProfileMapper mapper,
    TimeProvider time,
    IOptionsSnapshot<EmailChangeOptions> options,
    ILogger<EmailChangeService> logger)
{
    private const string StartOperation = "start";
    private const string ResendOperation = "resend";
    private const string ConfirmOperation = "confirm";

    public async Task<ApiResult<EmailChangePendingResponse>> StartAsync(
        Guid actorUserId, string userId, EmailChangeRequest request, CancellationToken cancellationToken)
    {
        if (Precheck(actorUserId, userId) is { } denied)
        {
            return denied;
        }

        if (UserEmail.Validate(request.NewEmail) is { } emailError)
        {
            return ApiProblem.Validation("newEmail", emailError);
        }

        var newEmail = UserEmail.Normalize(request.NewEmail!);
        var method = options.Value.Method;
        var secret = LoginSecrets.NewSecret(method);
        EmailChangeChallenge challenge;
        await using (var session = await sessions.BeginAsync(cancellationToken))
        {
            if (await session.LockUserAsync(actorUserId, cancellationToken) is not { Status: UserStatus.Active } user)
            {
                return ApiProblem.InvalidSession();
            }

            if (newEmail == user.Email)
            {
                return Reject(actorUserId, null, StartOperation, ApiProblem.Conflict("same_email", "The new email is the current one."));
            }

            if (await session.IsEmailTakenAsync(newEmail, cancellationToken))
            {
                return Reject(actorUserId, null, StartOperation, EmailTaken());
            }

            var now = time.GetUtcNow();
            var previous = await session.LockOpenEmailChallengeAsync(user.Id, cancellationToken);
            if (CheckSendAllowed(user.Id, previous, now) is { } tooEarly)
            {
                return Reject(actorUserId, previous?.Id, StartOperation, tooEarly);
            }

            if (previous is not null)
            {
                // Saved first: the partial unique index allows one open challenge per user.
                previous.Consume(EmailChangeConsumedReason.Replaced, now);
                await session.SaveAsync(cancellationToken);
            }

            challenge = EmailChangeChallenge.Create(user.Id, method, newEmail, secrets.Hash(method, secret), now);
            session.Add(challenge);
            await session.SaveAsync(cancellationToken);
            await session.CommitAsync(cancellationToken);
        }

        logger.Challenge("created", actorUserId, challenge.Id, LoginChallengeMethods.ToName(method));
        return await SendAsync(challenge, secret);
    }

    public async Task<ApiResult<EmailChangePendingResponse>> ResendAsync(
        Guid actorUserId, string userId, EmailChangeResendRequest request, CancellationToken cancellationToken)
    {
        if (Precheck(actorUserId, userId) is { } denied)
        {
            return denied;
        }

        if (!Guid.TryParse(request.ChallengeId, out var challengeId))
        {
            return ApiProblem.Validation("challengeId", "challengeId is required.");
        }

        string secret;
        EmailChangeChallenge? challenge;
        await using (var session = await sessions.BeginAsync(cancellationToken))
        {
            if (await session.LockUserAsync(actorUserId, cancellationToken) is not { Status: UserStatus.Active })
            {
                return ApiProblem.InvalidSession();
            }

            challenge = await session.LockEmailChallengeAsync(challengeId, actorUserId, cancellationToken);
            var now = time.GetUtcNow();
            if ((ClosedProblem(challenge) ?? CheckSendAllowed(actorUserId, challenge, now)) is { } problem)
            {
                return Reject(actorUserId, challengeId, ResendOperation, problem);
            }

            secret = LoginSecrets.NewSecret(challenge!.Method);
            challenge.Reissue(secrets.Hash(challenge.Method, secret), now);
            await session.SaveAsync(cancellationToken);
            await session.CommitAsync(cancellationToken);
        }

        logger.Challenge("resent", actorUserId, challenge.Id, LoginChallengeMethods.ToName(challenge.Method));
        return await SendAsync(challenge, secret);
    }

    public async Task<ApiResult<UserProfileResponse>> ConfirmAsync(
        Guid actorUserId, string userId, EmailChangeConfirmRequest request, CancellationToken cancellationToken)
    {
        if (Precheck(actorUserId, userId) is { } denied)
        {
            return denied;
        }

        if (ParseConfirmation(request) is not { } parsed)
        {
            return ApiProblem.Validation("body", "Send either challengeId with a 6-digit code, or token.");
        }

        var (challengeId, method, secret) = parsed;
        await using var session = await sessions.BeginAsync(cancellationToken);
        if (await session.LockUserAsync(actorUserId, cancellationToken) is not { } user)
        {
            return ApiProblem.InvalidSession();
        }

        var challenge = await session.LockEmailChallengeAsync(challengeId, actorUserId, cancellationToken);
        if (challenge?.Method != method)
        {
            challenge = null;
        }

        var now = time.GetUtcNow();
        if (ClosedProblem(challenge) is { } closed)
        {
            return Reject(actorUserId, challengeId, ConfirmOperation, closed);
        }

        if (now >= challenge!.ExpiresAt)
        {
            return Reject(actorUserId, challengeId, ConfirmOperation, InvalidConfirmation(), "expired");
        }

        if (user.Status != UserStatus.Active)
        {
            challenge.Consume(EmailChangeConsumedReason.UserInactive, now);
            await session.SaveAsync(cancellationToken);
            await session.CommitAsync(cancellationToken);
            return Reject(actorUserId, challengeId, ConfirmOperation, ApiProblem.InvalidSession(), "user_inactive");
        }

        if (!secrets.Matches(challenge.SecretHash, method, secret))
        {
            if (method == LoginChallengeMethod.MagicLink)
            {
                return Reject(actorUserId, challengeId, ConfirmOperation, InvalidConfirmation(), "wrong_secret");
            }

            var exhausted = challenge.RecordWrongCode(now);
            await session.SaveAsync(cancellationToken);
            await session.CommitAsync(cancellationToken);
            return exhausted
                ? Reject(actorUserId, challengeId, ConfirmOperation,
                    ApiProblem.BadRequest("attempts_exhausted", "The code is wrong and no attempts are left. Start a new email change."))
                : Reject(actorUserId, challengeId, ConfirmOperation, InvalidConfirmation(), "wrong_secret");
        }

        user.Email = challenge.NewEmail;
        user.UpdatedAt = now;
        if (await session.SaveAsync(cancellationToken) == SaveOutcome.EmailTaken)
        {
            // Only the UPDATE was undone; the challenge is closed so the client does not retry it.
            challenge.Consume(EmailChangeConsumedReason.EmailConflict, now);
            await session.SaveAsync(cancellationToken);
            await session.CommitAsync(cancellationToken);
            return Reject(actorUserId, challengeId, ConfirmOperation, EmailTaken());
        }

        challenge.Consume(EmailChangeConsumedReason.Confirmed, now);
        await session.SaveAsync(cancellationToken);
        await session.CommitAsync(cancellationToken);
        logger.Challenge("confirmed", actorUserId, challengeId, LoginChallengeMethods.ToName(method));
        return mapper.ToResponse(user);
    }

    /// <summary>Only the user themself, and only with a usable key; nothing is looked up before this.</summary>
    private ApiProblem? Precheck(Guid actorUserId, string userId)
    {
        if (!ProfileTarget.IsValidFormat(userId))
        {
            return ApiProblem.Validation("userId", "userId must be 1 to 128 characters: letters, digits, '_' or '-'.");
        }

        if (!ProfileTarget.IsSelf(actorUserId, userId))
        {
            return ApiProblem.Forbidden();
        }

        if (secrets.KeyProblem is not null)
        {
            logger.Unavailable("hmac_key");
            return ApiProblem.Unavailable();
        }

        return null;
    }

    private ApiProblem? CheckSendAllowed(Guid userId, EmailChangeChallenge? open, DateTimeOffset now)
    {
        if (open is not null && now < open.ResendAllowedAt)
        {
            return ApiProblem.TooManyRequests("resend_too_early", "An email was sent recently. Try again later.", open.ResendAllowedAt - now);
        }

        return sendLimiter.TryAcquire(userId)
            ? null
            : ApiProblem.TooManyRequests("rate_limited", "Too many emails were requested. Try again later.");
    }

    /// <summary>Why a challenge cannot be used any more, or <c>null</c> when it is open.</summary>
    private static ApiProblem? ClosedProblem(EmailChangeChallenge? challenge) => challenge?.ConsumedReason switch
    {
        null when challenge is null => InvalidConfirmation(),
        null => null,
        EmailChangeConsumedReason.AttemptsExhausted =>
            ApiProblem.TooManyRequests("attempts_exhausted", "Too many wrong codes. Start a new email change."),
        EmailChangeConsumedReason.AdminOverride or EmailChangeConsumedReason.EmailConflict => ApiProblem.Conflict(
            EmailChangeConsumedReasons.ToName(challenge.ConsumedReason.Value), "The email change was closed. Start a new one if needed."),
        _ => InvalidConfirmation(),
    };

    private async Task<ApiResult<EmailChangePendingResponse>> SendAsync(EmailChangeChallenge challenge, string secret)
    {
        var method = LoginChallengeMethods.ToName(challenge.Method);
        try
        {
            // Not tied to the request: the challenge is committed, so the email should go out.
            await emailSender.SendAsync(EmailChangeEmails.Create(challenge, secret, options.Value.MagicLinkUrl), CancellationToken.None);
        }
        catch (EmailDeliveryException exception)
        {
            logger.EmailFailed(challenge.UserId, challenge.Id, method, (exception.InnerException ?? exception).GetType().Name);
            var retryAfter = challenge.ResendAllowedAt - time.GetUtcNow();
            return new ApiProblem(
                StatusCodes.Status503ServiceUnavailable,
                "email_delivery_failed",
                "Email not sent",
                "The email could not be sent. The change is saved: request a new email via resend after the cooldown.",
                RetryAfter: retryAfter,
                Extensions: new Dictionary<string, object?>
                {
                    ["confirmationRequired"] = true,
                    ["method"] = method,
                    ["challengeId"] = challenge.Id,
                    ["retryAfterSeconds"] = ProblemResponses.RetryAfterSeconds(retryAfter),
                });
        }

        logger.Challenge("email_sent", challenge.UserId, challenge.Id, method);
        return EmailChangePendingResponse.From(challenge);
    }

    private ApiProblem Reject(Guid userId, Guid? challengeId, string operation, ApiProblem problem, string? reason = null)
    {
        logger.Rejected(userId, challengeId, operation, reason ?? problem.Code);
        return problem;
    }

    private static ConfirmationParts? ParseConfirmation(EmailChangeConfirmRequest request)
    {
        if (request.Token is not null)
        {
            return request.ChallengeId is null && request.Code is null
                && LoginSecrets.TryParseToken(request.Token, out var tokenChallengeId, out var tokenSecret)
                    ? new ConfirmationParts(tokenChallengeId, LoginChallengeMethod.MagicLink, tokenSecret)
                    : null;
        }

        return Guid.TryParse(request.ChallengeId, out var challengeId) && request.Code is { } code && LoginSecrets.IsWellFormedCode(code)
            ? new ConfirmationParts(challengeId, LoginChallengeMethod.Otp, code)
            : null;
    }

    private static ApiProblem InvalidConfirmation() =>
        ApiProblem.BadRequest("invalid_confirmation", "The code or link is invalid, expired or no longer usable.");

    private static ApiProblem EmailTaken() => ApiProblem.Conflict("email_taken", "The email is already used by another account.");

    private sealed record ConfirmationParts(Guid ChallengeId, LoginChallengeMethod Method, string Secret);
}
