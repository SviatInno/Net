using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac.Admin;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

public sealed class RoleAdminServiceTests
{
    private static readonly Guid Actor = Guid.NewGuid();
    private readonly FakeRoleRepository _roles = new();
    private readonly InlinePolicyChanges _changes = new();
    private readonly RoleAdminService _service;

    public RoleAdminServiceTests() =>
        _service = new RoleAdminService(_roles, _changes, new FakeTimeProvider(DateTimeOffset.Parse("2026-12-20T10:00:00Z")));

    [Fact]
    public async Task Create_NormalizesName_AndStagesTheRole()
    {
        var result = await _service.CreateAsync(Actor, new RoleRequest("  Editors ", "  "), CancellationToken.None);

        Assert.Null(result.Error);
        var role = Assert.Single(_roles.Items);
        Assert.Equal("editors", role.Name);
        Assert.Null(role.Description);
        Assert.Equal(role.Id, result.Value!.Id);
        Assert.Equal("CreateRole", Assert.Single(_changes.Operations).Name);
    }

    [Fact]
    public async Task Create_InvalidName_Is400_AndStagesNothing()
    {
        var result = await _service.CreateAsync(Actor, new RoleRequest("1-bad", null), CancellationToken.None);

        Assert.Equal(RbacAdminErrorKind.Validation, result.Error?.Kind);
        Assert.Contains("name", result.Error!.Errors!.Keys);
        Assert.Empty(_roles.Items);
    }

    [Fact]
    public async Task Create_TakenName_Is409()
    {
        _roles.Items.Add(NewRole("editors"));

        var result = await _service.CreateAsync(Actor, new RoleRequest("editors", null), CancellationToken.None);

        Assert.Equal("role_name_taken", result.Error?.Code);
        Assert.Single(_roles.Items);
    }

    [Fact]
    public async Task Replace_UnknownRole_Is404()
    {
        var result = await _service.ReplaceAsync(Actor, Guid.NewGuid().ToString(), new RoleRequest("x", null), CancellationToken.None);

        Assert.Equal(RbacAdminErrorKind.NotFound, result.Error?.Kind);
    }

    [Fact]
    public async Task Delete_RoleInUse_Is409_AndKeepsTheRole()
    {
        var role = NewRole("editors");
        _roles.Items.Add(role);
        _roles.RolesWithUsers.Add(role.Id);

        var result = await _service.DeleteAsync(Actor, role.Id.ToString(), CancellationToken.None);

        Assert.Equal("role_in_use", result.Error?.Code);
        Assert.Contains(role, _roles.Items);
    }

    [Fact]
    public async Task Delete_UnusedRole_RemovesIt()
    {
        var role = NewRole("editors");
        _roles.Items.Add(role);

        var result = await _service.DeleteAsync(Actor, role.Id.ToString(), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Empty(_roles.Items);
    }

    private static Role NewRole(string name) =>
        new() { Id = Guid.NewGuid(), Name = name, CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch };

    private sealed class InlinePolicyChanges : IRbacPolicyChanges
    {
        public List<AdminOperation> Operations { get; } = [];

        public Task<RbacAdminResult<T>> ExecuteAsync<T>(
            AdminOperation operation, Func<CancellationToken, Task<RbacAdminResult<T>>> change, Func<T, Guid>? idOf, CancellationToken cancellationToken)
        {
            Operations.Add(operation);
            return change(cancellationToken);
        }

        public void LogRejected(AdminOperation operation, RbacAdminError error) => Operations.Add(operation);
    }

    private sealed class FakeRoleRepository : IRoleRepository
    {
        public List<Role> Items { get; } = [];

        public HashSet<Guid> RolesWithGrants { get; } = [];

        public HashSet<Guid> RolesWithUsers { get; } = [];

        public Task<IReadOnlyList<Role>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>(Items.OrderBy(r => r.Name, StringComparer.Ordinal).ToList());

        public Task<Role?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(r => r.Id == id));

        public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.Any(r => r.Id == id));

        public Task<bool> AllExistAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult(ids.All(id => Items.Any(r => r.Id == id)));

        public Task<bool> NameExistsAsync(string name, CancellationToken cancellationToken) =>
            Task.FromResult(Items.Any(r => r.Name == name));

        public Task<bool> HasGrantsAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(RolesWithGrants.Contains(id));

        public Task<bool> HasUsersAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(RolesWithUsers.Contains(id));

        public void Add(Role role) => Items.Add(role);

        public void Remove(Role role) => Items.Remove(role);
    }
}
