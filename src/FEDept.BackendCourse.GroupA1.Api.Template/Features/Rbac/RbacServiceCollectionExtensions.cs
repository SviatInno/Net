using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

public static class RbacServiceCollectionExtensions
{
    public const string ReadinessTag = "ready";

    /// <summary>
    /// RBAC settings, the one-time bootstrap, the policy snapshot, the access check and the
    /// authorization policies. Requires <c>AddAuthenticationFeature</c> (the access cookie scheme).
    /// </summary>
    public static IServiceCollection AddRbac(this IServiceCollection services)
    {
        services.AddOptions<RbacOptions>()
            .Configure<IConfiguration>(RbacOptions.Bind)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<RbacOptions>, RbacOptionsValidator>();

        services.AddScoped<RbacBootstrapper>();
        services.AddSingleton<RbacPolicyStore>();
        services.AddScoped<AccessControl>();
        services.AddScoped<DefaultRoleAssignment>();

        services.AddScoped<IRbacPolicyReader, PostgresRbacPolicyReader>();
        services.AddScoped<IRbacPolicyChanges, RbacPolicyChanges>();
        services.AddScoped<IRbacManagerGuard, PostgresRbacManagerGuard>();
        services.AddScoped<IRoleRepository, EfRoleRepository>();
        services.AddScoped<IPermissionRepository, EfPermissionRepository>();
        services.AddScoped<IGrantRepository, EfGrantRepository>();
        services.AddScoped<IUserRoleRepository, EfUserRoleRepository>();

        services.AddScoped<RoleAdminService>();
        services.AddScoped<PermissionAdminService>();
        services.AddScoped<GrantAdminService>();
        services.AddScoped<UserRoleAdminService>();

        // Hosted services start in registration order: bootstrap first, then the first policy load.
        services.AddHostedService<RbacBootstrapHostedService>();
        services.AddHostedService<RbacPolicyWarmupHostedService>();

        // Deny by default: an endpoint without AllowAnonymous, RequireAuthorization or RequirePermission
        // needs a session (401) and then fails RBAC (403), because it declares no permission.
        services.AddAuthorizationBuilder()
            .AddPolicy(RbacAuthorization.PolicyName, RbacAuthorization.Policy)
            .SetFallbackPolicy(RbacAuthorization.FallbackPolicy);
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, RbacAuthorizationResultHandler>();

        services.AddHealthChecks()
            .AddCheck<RbacPolicyHealthCheck>(RbacPolicyHealthCheck.Name, tags: [ReadinessTag]);

        return services;
    }
}
