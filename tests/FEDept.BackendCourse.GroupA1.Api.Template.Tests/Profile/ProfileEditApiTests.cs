using System.Net;
using System.Net.Http.Json;
using System.Text;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Authentication;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.EmailChange;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

/// <summary>PATCH /users/{userId}. <c>UserId</c> has users@update only; <c>AdminId</c> also users@update_any and rbac@manage.</summary>
[Collection(PostgresCollection.Name)]
public sealed class ProfileEditApiTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    private Task<HttpResponseMessage> PatchAsync(Guid target, object body, Guid actor) =>
        SendAsync(HttpMethod.Patch, $"/users/{target}", body, actor);

    private Task<HttpResponseMessage> PatchRawAsync(Guid target, string json, Guid actor) =>
        SendContentAsync(HttpMethod.Patch, $"/users/{target}", new StringContent(json, Encoding.UTF8, "application/json"), actor);

    private async Task<User> UserAsync(Guid id)
    {
        await using var db = NewDb();
        return await db.Users.AsNoTracking().SingleAsync(u => u.Id == id);
    }

    [Fact]
    public async Task Self_ChangesDisplayName_AndGetsTheSafeProfile()
    {
        Api.Time.Advance(TimeSpan.FromMinutes(1));

        using var response = await PatchAsync(UserId, new { displayName = "  Анна " }, UserId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<Dictionary<string, object?>>(response);
        Assert.Equal(["createdAt", "displayName", "email", "id", "photoUrl", "status", "updatedAt"], body.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("Анна", (await UserAsync(UserId)).DisplayName);
        Assert.Equal(Api.Time.GetUtcNow(), (await UserAsync(UserId)).UpdatedAt, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task SameValues_AreANoOp_WithoutTouchingUpdatedAt()
    {
        var before = await UserAsync(AdminId);

        using var response = await PatchAsync(AdminId, new { email = before.Email.ToUpperInvariant(), status = "active", displayName = (string?)null }, AdminId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before.UpdatedAt, (await UserAsync(AdminId)).UpdatedAt);
    }

    [Theory]
    [InlineData("email")]
    [InlineData("status")]
    public async Task Self_WithoutUpdateAny_CannotSendAdminFields(string field)
    {
        var body = field == "email" ? (object)new { email = TestData.NewEmail() } : new { status = "blocked" };

        using var response = await PatchAsync(UserId, body, UserId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(UserStatus.Active, (await UserAsync(UserId)).Status);
    }

    [Fact]
    public async Task Foreign_WithoutUpdateAny_Is403_ForExistingAndMissingTargets()
    {
        using var existing = await PatchAsync(AdminId, new { displayName = "x" }, UserId);
        using var missing = await PatchAsync(Guid.NewGuid(), new { displayName = "x" }, UserId);

        Assert.Equal(HttpStatusCode.Forbidden, existing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
    }

    [Fact]
    public async Task WithoutUpdate_Is403()
    {
        var noRoles = await AddUserAsync(UserStatus.Active);

        using var response = await PatchAsync(noRoles, new { displayName = "x" }, noRoles);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Admin_ChangesAnotherUser_EmailNameAndStatus()
    {
        var email = TestData.NewEmail("new");

        using var response = await PatchAsync(UserId, new { displayName = "Bob", email = $" {email.ToUpperInvariant()} ", status = "blocked" }, AdminId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = await UserAsync(UserId);
        Assert.Equal(("Bob", email, UserStatus.Blocked), (user.DisplayName, user.Email, user.Status));
        Assert.Empty(Api.Emails.Sent);
        Assert.Contains(Api.Logs.Entries, e => e.Contains("User status changed") && e.Contains("from active to blocked"));
        Assert.DoesNotContain(Api.Logs.Entries, e => e.Contains(email) || e.Contains("Bob"));
    }

    [Fact]
    public async Task MissingTarget_Is404_ForAdmin()
    {
        using var response = await PatchAsync(Guid.NewGuid(), new { displayName = "x" }, AdminId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(UserStatus.Pending)]
    [InlineData(UserStatus.Deleting)]
    [InlineData(UserStatus.Deleted)]
    public async Task TargetsOutsideActiveAndBlocked_Are409(UserStatus status)
    {
        var target = await AddUserAsync(status);

        using var response = await PatchAsync(target, new { status = "active" }, AdminId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("user_state", (await ProblemAsync(response)).Code);
        Assert.Equal(status, (await UserAsync(target)).Status);
    }

    [Fact]
    public async Task TakenEmail_Is409()
    {
        var taken = (await UserAsync(AdminId)).Email;

        using var response = await PatchAsync(UserId, new { email = taken }, AdminId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("email_taken", (await ProblemAsync(response)).Code);
    }

    [Fact]
    public async Task ConcurrentChangesToOneEmail_OneWins_TheOtherGets409()
    {
        var first = await AddUserAsync(UserStatus.Active);
        var second = await AddUserAsync(UserStatus.Active);
        var email = TestData.NewEmail("race");

        var responses = await Task.WhenAll(
            PatchAsync(first, new { email }, AdminId),
            PatchAsync(second, new { email }, AdminId));

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict],
            responses.Select(r => r.StatusCode).Order());
        await using var db = NewDb();
        Assert.Equal(1, await db.Users.CountAsync(u => u.Email == email));
    }

    [Fact]
    public async Task DirectEmailChange_ClosesTheTargetsOwnChallenge_AsAdminOverride()
    {
        using (var started = await PostAsync($"/users/{UserId}/email-change", new { newEmail = TestData.NewEmail("self") }, UserId))
        {
            Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        }

        using var response = await PatchAsync(UserId, new { email = TestData.NewEmail("admin-set") }, AdminId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var db = NewDb();
        Assert.Equal(EmailChangeConsumedReason.AdminOverride, (await db.EmailChangeChallenges.SingleAsync(c => c.UserId == UserId)).ConsumedReason);
    }

    [Fact]
    public async Task Blocking_ClosesChallenges_AndEndsTheSessions()
    {
        await using (var db = NewDb())
        {
            db.LoginChallenges.Add(LoginChallenge.Create(Guid.NewGuid(), UserId, LoginChallengeMethod.Otp, [1], Api.Time.GetUtcNow()));
            await db.SaveChangesAsync();
        }

        var tokens = Api.Services.GetRequiredService<TokenService>().IssuePair(UserId);

        using var response = await PatchAsync(UserId, new { status = "blocked" }, AdminId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using (var db = NewDb())
        {
            Assert.Equal(LoginChallengeConsumedReason.UserInactive, (await db.LoginChallenges.SingleAsync(c => c.UserId == UserId)).ConsumedReason);
        }

        using var access = await GetAsync($"/users/{UserId}", UserId);
        Assert.Equal(HttpStatusCode.Unauthorized, access.StatusCode);
        var refresh = new HttpRequestMessage(HttpMethod.Post, "/auth/refresh");
        refresh.Headers.Add("Cookie", $"{AuthCookies.RefreshCookie}={tokens.RefreshToken}");
        using var refreshed = await Client.SendAsync(refresh);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshed.StatusCode);

        using var unblocked = await PatchAsync(UserId, new { status = "active" }, AdminId);
        Assert.Equal(HttpStatusCode.OK, unblocked.StatusCode);
    }

    [Fact]
    public async Task BlockingTheLastActiveRbacManager_Is409_WithoutChanges()
    {
        using var response = await PatchAsync(AdminId, new { status = "blocked", displayName = "x" }, AdminId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("last_rbac_manager", (await ProblemAsync(response)).Code);
        var admin = await UserAsync(AdminId);
        Assert.Equal((UserStatus.Active, (string?)null), (admin.Status, admin.DisplayName));
    }

    [Fact]
    public async Task BlockingAManager_IsAllowed_WhileAnotherActiveOneRemains()
    {
        var roles = new[] { await RoleIdAsync(RbacCatalog.Roles.Admin), await RoleIdAsync(RbacCatalog.Roles.User) };
        using (var assigned = await PutAsync($"/admin/rbac/users/{UserId}/roles", new { roleIds = roles }))
        {
            Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        }

        using var response = await PatchAsync(AdminId, new { status = "blocked" }, UserId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var last = await PatchAsync(UserId, new { status = "blocked" }, UserId);
        Assert.Equal(HttpStatusCode.Conflict, last.StatusCode);
    }

    [Theory]
    [InlineData("""{"displayName":"a","displayName":"b"}""")]
    [InlineData("""{"updatedAt":"2026-01-01T00:00:00Z"}""")]
    [InlineData("""{}""")]
    [InlineData("""not json""")]
    public async Task InvalidBodies_Are400(string json)
    {
        using var response = await PatchRawAsync(UserId, json, UserId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task NonJsonContentType_Is415()
    {
        using var response = await SendContentAsync(HttpMethod.Patch, $"/users/{UserId}", new StringContent("displayName=x"), UserId);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task CrossOriginWithoutCsrfHeader_Is403()
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, $"/users/{UserId}") { Content = JsonContent.Create(new { displayName = "x" }) };
        request.Headers.Add("Origin", "https://evil.example");
        request.Headers.Add("Cookie", $"{AuthCookies.AccessCookie}={Api.Services.GetRequiredService<TokenService>().IssuePair(UserId).AccessToken}");

        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("csrf_rejected", (await ProblemAsync(response)).Code);
    }

    [Fact]
    public async Task Writes_AreLimitedTo30AnHourPerUser()
    {
        for (var i = 0; i < 30; i++)
        {
            using var allowed = await PatchAsync(UserId, new { displayName = $"n{i}" }, UserId);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var limited = await SendAsync(HttpMethod.Delete, $"/users/{UserId}/photo", actor: UserId);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }
}
