using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FEDept.BackendCourse.GroupA1.Api.Template.Data;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;

/// <summary>
/// Becoming <c>active</c> gives the default <c>user</c> role in the same transaction (task A5).
/// Each test owns a database where RBAC was bootstrapped with a separate admin user.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DefaultRoleAssignmentTests(PostgresFixture postgres) : IAsyncLifetime
{
    private string _connectionString = null!;
    private Guid _adminId;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateDatabaseAsync();
        _adminId = Guid.NewGuid();
        await using var db = NewDb();
        db.Users.Add(new User
        {
            Id = _adminId,
            Email = TestData.NewEmail("admin"),
            PasswordHash = "not-a-real-hash",
            Status = UserStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_connectionString).Options);

    private ApiFactory Api(bool confirmation, string method = "Otp", bool bootstrap = true) =>
        new(_connectionString, new Dictionary<string, string?>
        {
            ["Registration:ConfirmationEnabled"] = confirmation.ToString(),
            ["Registration:ConfirmationMethod"] = method,
            ["Registration:RegisterRateLimit:PermitLimit"] = "1000",
            [RbacOptions.BootstrapAdminUserIdKey] = bootstrap ? _adminId.ToString() : null,
        });

    private async Task<string[]> RolesOfAsync(Guid userId)
    {
        await using var db = NewDb();
        return await db.UserRoles
            .Where(ur => ur.UserId == userId)
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name)
            .OrderBy(n => n)
            .ToArrayAsync();
    }

    private async Task<long> VersionAsync()
    {
        await using var db = NewDb();
        return (await db.RbacPolicyState.AsNoTracking().SingleAsync()).Version;
    }

    private async Task<Guid> UserIdOfAsync(string email)
    {
        await using var db = NewDb();
        return await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
    }

    private static async Task<AccessDecision> AuthorizeAsync(ApiFactory api, Guid userId, string action)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccessControl>()
            .AuthorizeAsync(userId, RbacCatalog.Permissions.Users, action, CancellationToken.None);
    }

    [Fact]
    public async Task RegistrationWithoutConfirmation_AssignsUserRole()
    {
        await using var api = Api(confirmation: false);
        using var client = api.CreateApiClient();
        var version = await VersionAsync();
        var email = TestData.NewEmail();

        using var response = await client.RegisterAsync(email);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var userId = await UserIdOfAsync(email);
        Assert.Equal(["user"], await RolesOfAsync(userId));
        Assert.Equal(version, await VersionAsync());
    }

    [Fact]
    public async Task ActiveUser_GetsOwnProfileRights_FromRbac()
    {
        await using var api = Api(confirmation: false);
        using var client = api.CreateApiClient();
        var email = TestData.NewEmail();
        using var _ = await client.RegisterAsync(email);
        var userId = await UserIdOfAsync(email);

        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(api, userId, RbacCatalog.UserActions.Read));
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(api, userId, RbacCatalog.UserActions.Update));
        Assert.Equal(AccessDecision.Allowed, await AuthorizeAsync(api, userId, RbacCatalog.UserActions.Delete));
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(api, userId, RbacCatalog.UserActions.ReadAny));
        Assert.Equal(AccessDecision.Denied, await AuthorizeAsync(api, userId, RbacCatalog.UserActions.List));
    }

    [Fact]
    public async Task PendingUser_HasNoRole_UntilOtpConfirmation()
    {
        await using var api = Api(confirmation: true);
        using var client = api.CreateApiClient();
        var email = TestData.NewEmail();

        using var register = await client.RegisterAsync(email);
        Assert.Equal(HttpStatusCode.Accepted, register.StatusCode);
        var attemptId = (await register.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("attemptId").GetGuid();
        var userId = await UserIdOfAsync(email);
        Assert.Empty(await RolesOfAsync(userId));

        using var confirm = await client.ConfirmCodeAsync(attemptId, api.Emails.LastCodeFor(email));

        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        Assert.Equal(["user"], await RolesOfAsync(userId));
    }

    [Fact]
    public async Task MagicLinkConfirmation_AssignsUserRole()
    {
        await using var api = Api(confirmation: true, method: "MagicLink");
        using var client = api.CreateApiClient();
        var email = TestData.NewEmail();
        using var _ = await client.RegisterAsync(email);
        var userId = await UserIdOfAsync(email);

        using var confirm = await client.ConfirmTokenAsync(api.Emails.LastTokenFor(email));

        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        Assert.Equal(["user"], await RolesOfAsync(userId));
    }

    [Fact]
    public async Task FailedConfirmation_AssignsNothing()
    {
        await using var api = Api(confirmation: true);
        using var client = api.CreateApiClient();
        var email = TestData.NewEmail();
        using var register = await client.RegisterAsync(email);
        var attemptId = (await register.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("attemptId").GetGuid();

        using var confirm = await client.ConfirmCodeAsync(attemptId, TestData.WrongCode(api.Emails.LastCodeFor(email)));

        Assert.Equal(HttpStatusCode.BadRequest, confirm.StatusCode);
        Assert.Empty(await RolesOfAsync(await UserIdOfAsync(email)));
    }

    [Fact]
    public async Task ExistingAssignment_IsKept_WithoutDuplicates()
    {
        await using var api = Api(confirmation: true);
        using var client = api.CreateApiClient();
        var email = TestData.NewEmail();
        using var register = await client.RegisterAsync(email);
        var attemptId = (await register.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("attemptId").GetGuid();
        var userId = await UserIdOfAsync(email);

        // An administrator gave the pending user the role in advance.
        await using (var db = NewDb())
        {
            var roleId = await db.Roles.Where(r => r.Name == "user").Select(r => r.Id).SingleAsync();
            db.UserRoles.Add(new UserRole { UserId = userId, RoleId = roleId });
            await db.SaveChangesAsync();
        }

        using var confirm = await client.ConfirmCodeAsync(attemptId, api.Emails.LastCodeFor(email));

        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        Assert.Equal(["user"], await RolesOfAsync(userId));
    }

    [Fact]
    public async Task BeforeBootstrap_NoRoleIsAssigned_AndTheBootstrapAssignsItLater()
    {
        var email = TestData.NewEmail();
        await using (var api = Api(confirmation: false, bootstrap: false))
        {
            using var client = api.CreateApiClient();
            using var response = await client.RegisterAsync(email);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Contains(api.Logs.Entries, e => e.Contains("Default role not assigned"));
        }

        var userId = await UserIdOfAsync(email);
        Assert.Empty(await RolesOfAsync(userId));

        await using (var api = Api(confirmation: false))
        {
            _ = api.Services;
        }

        Assert.Equal(["user"], await RolesOfAsync(userId));
    }
}
