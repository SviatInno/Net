namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;

/// <summary>Challenge id, method, event and result; never the addresses, codes, tokens or hashes.</summary>
internal static partial class EmailChangeLog
{
    [LoggerMessage(EventId = 5200, Level = LogLevel.Information,
        Message = "Email change {Event}: user {UserId}, challenge {ChallengeId}, method {Method}")]
    public static partial void Challenge(this ILogger logger, string @event, Guid userId, Guid challengeId, string method);

    [LoggerMessage(EventId = 5201, Level = LogLevel.Warning,
        Message = "Email change rejected: user {UserId}, challenge {ChallengeId}, operation {Operation}, reason {Reason}")]
    public static partial void Rejected(this ILogger logger, Guid userId, Guid? challengeId, string operation, string reason);

    [LoggerMessage(EventId = 5202, Level = LogLevel.Error,
        Message = "Email change email failed: user {UserId}, challenge {ChallengeId}, method {Method} ({ExceptionType})")]
    public static partial void EmailFailed(this ILogger logger, Guid userId, Guid challengeId, string method, string exceptionType);

    [LoggerMessage(EventId = 5203, Level = LogLevel.Error,
        Message = "Email change unavailable: {Reason}")]
    public static partial void Unavailable(this ILogger logger, string reason);
}
