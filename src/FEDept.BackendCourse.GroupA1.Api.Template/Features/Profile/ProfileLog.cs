namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;

/// <summary>
/// Audit of profile reads. Never logged: email, display name, photo URL or bytes, the storage key,
/// secrets, roles or the response body.
/// </summary>
internal static partial class ProfileLog
{
    [LoggerMessage(EventId = 5000, Level = LogLevel.Information,
        Message = "Profile read: {Operation} {Scope} by {ActorUserId} of {TargetUserId}: {Result} in {DurationMs} ms (request {RequestId})")]
    public static partial void Read(
        this ILogger logger, string operation, string scope, Guid actorUserId, string targetUserId, string result, long durationMs, string requestId);

    [LoggerMessage(EventId = 5001, Level = LogLevel.Warning,
        Message = "Profile access denied: {Operation} {Path} needs {Permission} for {ActorUserId} (request {RequestId})")]
    public static partial void Denied(
        this ILogger logger, string operation, string path, string permission, Guid actorUserId, string requestId);

    [LoggerMessage(EventId = 5002, Level = LogLevel.Error,
        Message = "Profile read unavailable: {Operation} {Reason} for {ActorUserId} (request {RequestId})")]
    public static partial void Unavailable(this ILogger logger, string operation, string reason, Guid actorUserId, string requestId);

    [LoggerMessage(EventId = 5003, Level = LogLevel.Error,
        Message = "Photo object missing for a stored key: user {TargetUserId} (request {RequestId})")]
    public static partial void PhotoObjectMissing(this ILogger logger, Guid targetUserId, string requestId);
}
