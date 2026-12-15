using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

/// <summary>
/// Loads the policy at startup, after the bootstrap. A failure is logged by the store and does not
/// stop the application: readiness stays unhealthy and protected operations return 503 until a load succeeds.
/// </summary>
internal sealed class RbacPolicyWarmupHostedService(RbacPolicyStore store) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await store.RefreshAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Logged by the store (snapshot errors) or reported by readiness (database errors).
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Readiness: healthy only when a snapshot of the current database version is loaded (loading it if
/// needed), i.e. when protected operations can be authorized right now. The response has no details.
/// </summary>
internal sealed class RbacPolicyHealthCheck(RbacPolicyStore store) : IHealthCheck
{
    public const string Name = "rbac_policy";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await store.RefreshAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus);
        }
    }
}
