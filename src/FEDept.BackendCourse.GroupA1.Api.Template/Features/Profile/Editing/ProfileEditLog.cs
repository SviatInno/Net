namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Editing;

/// <summary>Audit of profile changes: field names and results only, never old or new values.</summary>
internal static partial class ProfileEditLog
{
    [LoggerMessage(EventId = 5100, Level = LogLevel.Information,
        Message = "Profile changed: {ActorUserId} changed {TargetUserId}, fields {Fields}, result {Result}")]
    public static partial void Changed(this ILogger logger, Guid actorUserId, Guid targetUserId, string fields, string result);

    [LoggerMessage(EventId = 5101, Level = LogLevel.Warning,
        Message = "Profile change rejected: {ActorUserId} on {TargetUserId}, fields {Fields}, code {Code}")]
    public static partial void Rejected(this ILogger logger, Guid actorUserId, string targetUserId, string fields, string code);

    [LoggerMessage(EventId = 5102, Level = LogLevel.Information,
        Message = "User status changed: {ActorUserId} changed {TargetUserId} from {From} to {To}")]
    public static partial void StatusChanged(this ILogger logger, Guid actorUserId, Guid targetUserId, string from, string to);

    [LoggerMessage(EventId = 5103, Level = LogLevel.Warning,
        Message = "Email unique conflict: {Operation} for {TargetUserId}")]
    public static partial void EmailConflict(this ILogger logger, string operation, Guid targetUserId);
}
