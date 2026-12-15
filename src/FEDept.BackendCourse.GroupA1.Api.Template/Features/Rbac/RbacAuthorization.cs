using System.Text.RegularExpressions;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

/// <summary>The permission and action a protected endpoint requires. Fixed on the server, never chosen by the client.</summary>
public sealed record RequiredPermission(string Permission, string Action);

public static partial class RbacEndpointConventionBuilderExtensions
{
    /// <summary>
    /// Protects the endpoint with RBAC: an active session (401 otherwise, before RBAC), then
    /// <c>permission@action</c> through at least one of the user's roles (403 otherwise, before the
    /// handler runs). If the current policy cannot be loaded the answer is 503.
    /// </summary>
    /// <exception cref="ArgumentException">A name is not normalized (lower case, <c>^[a-z][a-z0-9._-]{0,63}$</c>).</exception>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission, string action)
        where TBuilder : IEndpointConventionBuilder
    {
        if (!NameRegex().IsMatch(permission))
        {
            throw new ArgumentException($"Permission '{permission}' is not a normalized RBAC name.", nameof(permission));
        }

        if (!NameRegex().IsMatch(action))
        {
            throw new ArgumentException($"Action '{action}' is not a normalized RBAC name.", nameof(action));
        }

        builder.WithMetadata(new RequiredPermission(permission, action));
        return builder.RequireAuthorization(RbacAuthorization.PolicyName);
    }

    [GeneratedRegex(RbacModelConfiguration.NamePattern)]
    private static partial Regex NameRegex();
}

/// <summary>The RBAC step of every protected request; evaluated only for an authenticated user.</summary>
public sealed class PermissionRequirement : IAuthorizationRequirement
{
    public static readonly PermissionRequirement Instance = new();
}

public static class RbacAuthorization
{
    /// <summary>Policy of endpoints marked with <c>RequirePermission</c>.</summary>
    public const string PolicyName = "rbac";

    internal const string DeniedReason = "rbac_denied";
    internal const string UnavailableReason = "rbac_unavailable";
    internal const string NotConfiguredReason = "rbac_not_configured";

    /// <summary>Access cookie session, then RBAC.</summary>
    public static AuthorizationPolicy Policy { get; } = new AuthorizationPolicyBuilder(AccessCookieAuthenticationHandler.SchemeName)
        .RequireAuthenticatedUser()
        .AddRequirements(PermissionRequirement.Instance)
        .Build();

    /// <summary>
    /// Endpoints with no authorization metadata at all. The same RBAC step, but without a separate
    /// session requirement so that requests that matched no application endpoint (404, 405 from
    /// routing) pass through; a real endpoint still answers 401 without a session and 403 with one.
    /// </summary>
    public static AuthorizationPolicy FallbackPolicy { get; } = new AuthorizationPolicyBuilder(AccessCookieAuthenticationHandler.SchemeName)
        .AddRequirements(PermissionRequirement.Instance)
        .Build();

    /// <summary>
    /// The operation id for audit events: the endpoint name, otherwise its route pattern.
    /// </summary>
    internal static string OperationOf(HttpContext http)
    {
        var endpoint = http.GetEndpoint();
        return endpoint?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName
            ?? (endpoint as RouteEndpoint)?.RoutePattern.RawText
            ?? "unknown";
    }
}

/// <summary>
/// Runs <see cref="AccessControl"/> for the endpoint's <see cref="RequiredPermission"/>. An endpoint
/// that reaches RBAC without one (the fallback policy) is denied: nothing is allowed by omission.
/// </summary>
internal sealed class PermissionAuthorizationHandler(AccessControl accessControl, ILogger<PermissionAuthorizationHandler> logger)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.Resource is not HttpContext http)
        {
            return;
        }

        // Routing matched no application endpoint: it answers 404/405 itself, there is nothing to protect.
        if (http.GetEndpoint() is not RouteEndpoint)
        {
            context.Succeed(requirement);
            return;
        }

        // No session: the request fails and is challenged with 401; RBAC is not consulted.
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var operation = RbacAuthorization.OperationOf(http);
        var userId = context.User.GetUserId();
        if (http.GetEndpoint()!.Metadata.GetMetadata<RequiredPermission>() is not { } required)
        {
            logger.EndpointNotConfigured(userId, operation);
            context.Fail(new AuthorizationFailureReason(this, RbacAuthorization.NotConfiguredReason));
            return;
        }

        switch (await accessControl.AuthorizeAsync(userId, required.Permission, required.Action, http.RequestAborted))
        {
            case AccessDecision.Allowed:
                context.Succeed(requirement);
                break;
            case AccessDecision.Denied:
                logger.AccessDenied(userId, required.Permission, required.Action, operation);
                context.Fail(new AuthorizationFailureReason(this, RbacAuthorization.DeniedReason));
                break;
            default:
                logger.AccessUnavailable(userId, required.Permission, required.Action, operation);
                context.Fail(new AuthorizationFailureReason(this, RbacAuthorization.UnavailableReason));
                break;
        }
    }
}

/// <summary>
/// Shapes RBAC failures: 503 when the policy is unavailable, otherwise 403 with a generic problem
/// (no roles, permissions or hints about the target resource). 401 stays with authentication.
/// </summary>
internal sealed class RbacAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (!authorizeResult.Forbidden)
        {
            return _default.HandleAsync(next, context, policy, authorizeResult);
        }

        var reasons = authorizeResult.AuthorizationFailure?.FailureReasons ?? [];
        if (reasons.Any(r => r.Message == RbacAuthorization.UnavailableReason))
        {
            return DatabaseUnavailableExceptionHandler.WriteAsync(context);
        }

        return ProblemResponses.WriteAsync(
            context,
            StatusCodes.Status403Forbidden,
            "forbidden",
            "Forbidden",
            "You do not have access to this operation.");
    }
}
