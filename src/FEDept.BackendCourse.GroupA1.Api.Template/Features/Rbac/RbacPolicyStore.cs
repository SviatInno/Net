using System.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using Microsoft.EntityFrameworkCore;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;

/// <summary>
/// Holds the current policy snapshot of this instance. The database is the source of truth: a
/// snapshot is used only while its version equals <c>rbac_policy_state.version</c>. A new snapshot is
/// built separately from one consistent read and replaces the old one only after it fully loaded and
/// validated. Reloads are serialized, so concurrent requests trigger one load.
/// </summary>
public sealed class RbacPolicyStore(IServiceScopeFactory scopes, ILogger<RbacPolicyStore> logger)
{
    private readonly SemaphoreSlim _reload = new(1, 1);
    private volatile RbacPolicySnapshot? _current;

    /// <summary>The last successfully loaded snapshot; <c>null</c> before the first load.</summary>
    public RbacPolicySnapshot? Current => _current;

    /// <summary>
    /// A snapshot whose version is at least <paramref name="databaseVersion"/>, loading one if needed.
    /// </summary>
    /// <exception cref="RbacPolicyInvalidException">The stored policy is inconsistent.</exception>
    /// <remarks>Database errors propagate; the caller treats every failure as "policy unavailable".</remarks>
    public async Task<RbacPolicySnapshot> GetAsync(long databaseVersion, CancellationToken cancellationToken)
    {
        if (_current is { } current && current.Version == databaseVersion)
        {
            return current;
        }

        await _reload.WaitAsync(cancellationToken);
        try
        {
            // Another request may have loaded it while this one waited.
            if (_current is { } loaded && loaded.Version >= databaseVersion)
            {
                return loaded;
            }

            var snapshot = await LoadAsync(cancellationToken);
            if (snapshot.Version < databaseVersion)
            {
                // Cannot happen with a single database; never fall back to an older policy.
                throw new RbacPolicyInvalidException("version_regressed");
            }

            return snapshot;
        }
        finally
        {
            _reload.Release();
        }
    }

    /// <summary>Loads the snapshot of the current database version (startup and readiness).</summary>
    public async Task<RbacPolicySnapshot> RefreshAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var version = await db.RbacPolicyState.AsNoTracking().Select(s => s.Version).SingleAsync(cancellationToken);
        return await GetAsync(version, cancellationToken);
    }

    private async Task<RbacPolicySnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        var previous = _current?.Version;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            // One consistent view: the version and the data it describes.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
            var version = await db.RbacPolicyState.AsNoTracking().Select(s => s.Version).SingleAsync(cancellationToken);
            var roleIds = await db.Roles.AsNoTracking().Select(r => r.Id).ToListAsync(cancellationToken);
            var permissions = await db.Permissions.AsNoTracking()
                .Select(p => new RbacPolicySnapshot.PermissionData(p.Id, p.Name, p.Actions.Select(a => a.Action).ToList()))
                .ToListAsync(cancellationToken);
            var grants = await db.RoleGrants.AsNoTracking()
                .Select(g => new RbacPolicySnapshot.GrantData(g.RoleId, g.PermissionId, g.AllActions, g.Actions.Select(a => a.Action).ToList()))
                .ToListAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var snapshot = RbacPolicySnapshot.Create(version, roleIds, permissions, grants);
            _current = snapshot;
            logger.PolicyLoaded(snapshot.Version, previous);
            return snapshot;
        }
        catch (RbacPolicyInvalidException exception)
        {
            logger.PolicyInvalid(exception.Message, previous);
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.PolicyLoadFailed(exception.GetType().Name, previous);
            throw;
        }
    }
}
