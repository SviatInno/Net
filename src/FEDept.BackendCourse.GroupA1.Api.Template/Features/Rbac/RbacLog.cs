namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

/// <summary>
/// RBAC audit events. They carry ids, names from <see cref="RbacCatalog"/>, versions and results only:
/// never descriptions, request bodies, the policy snapshot, tokens, cookies or secrets.
/// Failures log the exception type only: driver messages can contain connection details.
/// </summary>
internal static partial class RbacLog
{
    [LoggerMessage(EventId = 3000, Level = LogLevel.Information,
        Message = "RBAC bootstrap completed: admin {AdminUserId}, users given the default role {UsersAssigned}, policy version {Version}")]
    public static partial void BootstrapCompleted(this ILogger logger, Guid adminUserId, int usersAssigned, long version);

    [LoggerMessage(EventId = 3001, Level = LogLevel.Information,
        Message = "RBAC bootstrap skipped: configuration already exists, policy version {Version}")]
    public static partial void BootstrapAlreadyConfigured(this ILogger logger, long version);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Warning,
        Message = "RBAC bootstrap waiting: RBAC is empty and " + RbacOptions.BootstrapAdminUserIdKey + " is not set; every protected operation is denied")]
    public static partial void BootstrapAdminNotConfigured(this ILogger logger);

    [LoggerMessage(EventId = 3003, Level = LogLevel.Error,
        Message = "RBAC bootstrap waiting: the configured admin user {AdminUserId} does not exist; every protected operation is denied")]
    public static partial void BootstrapAdminNotFound(this ILogger logger, Guid adminUserId);

    [LoggerMessage(EventId = 3004, Level = LogLevel.Error,
        Message = "RBAC bootstrap failed: {ExceptionType}")]
    public static partial void BootstrapFailed(this ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 3010, Level = LogLevel.Information,
        Message = "RBAC policy snapshot loaded: version {Version}, previous {PreviousVersion}")]
    public static partial void PolicyLoaded(this ILogger logger, long version, long? previousVersion);

    [LoggerMessage(EventId = 3011, Level = LogLevel.Error,
        Message = "RBAC policy snapshot rejected: {Reason}, previous {PreviousVersion}; protected operations return 503 until a valid policy loads")]
    public static partial void PolicyInvalid(this ILogger logger, string reason, long? previousVersion);

    [LoggerMessage(EventId = 3012, Level = LogLevel.Error,
        Message = "RBAC policy snapshot load failed: {ExceptionType}, previous {PreviousVersion}; protected operations return 503 until a valid policy loads")]
    public static partial void PolicyLoadFailed(this ILogger logger, string exceptionType, long? previousVersion);

    [LoggerMessage(EventId = 3013, Level = LogLevel.Warning,
        Message = "RBAC access check unavailable: {Reason}")]
    public static partial void PolicyUnavailable(this ILogger logger, string reason);

    [LoggerMessage(EventId = 3020, Level = LogLevel.Warning,
        Message = "Access denied: user {ActorUserId}, permission {Permission}, action {Action}, operation {Operation}")]
    public static partial void AccessDenied(this ILogger logger, Guid actorUserId, string permission, string action, string operation);

    [LoggerMessage(EventId = 3021, Level = LogLevel.Error,
        Message = "Access check unavailable: user {ActorUserId}, permission {Permission}, action {Action}, operation {Operation}")]
    public static partial void AccessUnavailable(this ILogger logger, Guid actorUserId, string permission, string action, string operation);

    [LoggerMessage(EventId = 3022, Level = LogLevel.Error,
        Message = "Access denied: operation {Operation} declares no permission and is not public; user {ActorUserId}")]
    public static partial void EndpointNotConfigured(this ILogger logger, Guid actorUserId, string operation);

    [LoggerMessage(EventId = 3030, Level = LogLevel.Warning,
        Message = "Default role not assigned: user {UserId} became active before the RBAC bootstrap; the bootstrap assigns it")]
    public static partial void DefaultRoleMissing(this ILogger logger, Guid userId);

    [LoggerMessage(EventId = 3040, Level = LogLevel.Information,
        Message = "RBAC changed: user {ActorUserId}, operation {Operation}, {EntityType} {EntityId}, policy version {Version}")]
    public static partial void AdminChanged(this ILogger logger, Guid actorUserId, string operation, string entityType, string? entityId, long version);

    [LoggerMessage(EventId = 3041, Level = LogLevel.Warning,
        Message = "RBAC admin operation rejected: user {ActorUserId}, operation {Operation}, {EntityType} {EntityId}, policy version {Version}, status {Status}, code {Code}")]
    public static partial void AdminRejected(this ILogger logger, Guid actorUserId, string operation, string entityType, string? entityId, long version, int status, string code);
}
