using System.Net;
using System.Text.Json;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

/// <summary>
/// GET /users/{userId}. Actors: <c>UserId</c> has the default role (users@read only), <c>AdminId</c>
/// also has users@read_any, and a user added after the bootstrap has no roles at all.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class UserProfileApiTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    private static readonly string[] ProfileFields = ["createdAt", "displayName", "email", "id", "photoUrl", "status", "updatedAt"];

    private async Task<Guid> AddProfileAsync(UserStatus status, string? displayName = null, string? photoKey = null)
    {
        var id = await AddUserAsync(status);
        await using var db = NewDb();
        var user = await db.Users.FindAsync(id);
        user!.DisplayName = displayName;
        user.PhotoKey = photoKey;
        await db.SaveChangesAsync();
        return id;
    }

    private async Task<string> EmailOfAsync(Guid id)
    {
        await using var db = NewDb();
        return (await db.Users.FindAsync(id))!.Email;
    }

    private static async Task<JsonElement> JsonOfAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task Self_ReturnsExactlyTheSafeProfile()
    {
        await using (var db = NewDb())
        {
            var user = await db.Users.FindAsync(UserId);
            user!.DisplayName = "Анна";
            user.PhotoKey = "users/secret-key.webp";
            await db.SaveChangesAsync();
        }

        using var response = await GetAsync($"/users/{UserId}", UserId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOfAsync(response);
        Assert.Equal(ProfileFields, body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(UserId.ToString(), body.GetProperty("id").GetString());
        Assert.Equal(await EmailOfAsync(UserId), body.GetProperty("email").GetString());
        Assert.Equal("Анна", body.GetProperty("displayName").GetString());
        Assert.Equal($"{ApiFactory.PublicApiBaseUrl}/users/{UserId}/photo", body.GetProperty("photoUrl").GetString());
        Assert.Equal("active", body.GetProperty("status").GetString());
        Assert.EndsWith("+00:00", body.GetProperty("createdAt").GetString());

        var raw = body.GetRawText();
        Assert.DoesNotContain("secret-key", raw);
        Assert.DoesNotContain("not-a-real-hash", raw);
    }

    [Fact]
    public async Task Self_WithoutNameOrPhoto_ReturnsNulls()
    {
        using var response = await GetAsync($"/users/{UserId}", UserId);

        var body = await JsonOfAsync(response);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("displayName").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("photoUrl").ValueKind);
    }

    [Theory]
    [InlineData(UserStatus.Pending, "pending", true)]
    [InlineData(UserStatus.Active, "active", true)]
    [InlineData(UserStatus.Blocked, "blocked", true)]
    [InlineData(UserStatus.Deleting, "deleting", false)]
    [InlineData(UserStatus.Deleted, "deleted", false)]
    public async Task Foreign_WithReadAny_SeesEveryStatus(UserStatus status, string name, bool photoShown)
    {
        var target = await AddProfileAsync(status, "Target", "users/t.webp");

        using var response = await GetAsync($"/users/{target}", AdminId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonOfAsync(response);
        Assert.Equal(ProfileFields, body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(name, body.GetProperty("status").GetString());
        Assert.Equal(photoShown, body.GetProperty("photoUrl").ValueKind == JsonValueKind.String);
    }

    [Fact]
    public async Task Foreign_WithoutReadAny_Is403_TheSameForExistingAndMissingTargets()
    {
        var existing = await AddProfileAsync(UserStatus.Active);

        using var forExisting = await GetAsync($"/users/{existing}", UserId);
        using var forMissing = await GetAsync($"/users/{Guid.NewGuid()}", UserId);

        Assert.Equal(HttpStatusCode.Forbidden, forExisting.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forMissing.StatusCode);
        Assert.Equal("forbidden", (await ProblemAsync(forExisting)).Code);
        Assert.Equal("forbidden", (await ProblemAsync(forMissing)).Code);
    }

    [Fact]
    public async Task WithoutRead_Is403_EvenForOwnProfile()
    {
        var noRoles = await AddProfileAsync(UserStatus.Active);

        using var own = await GetAsync($"/users/{noRoles}", noRoles);
        using var foreign = await GetAsync($"/users/{UserId}", noRoles);

        Assert.Equal(HttpStatusCode.Forbidden, own.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
    }

    [Fact]
    public async Task WithoutSession_Is401()
    {
        using var response = await SendAsync(HttpMethod.Get, $"/users/{UserId}", anonymous: true);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task MissingTarget_Is404_OnlyWithBothPermissions()
    {
        using var response = await GetAsync($"/users/{Guid.NewGuid()}", AdminId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", (await ProblemAsync(response)).Code);
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("A_b-1")]
    public async Task ValidNonUserIds_Are404(string userId)
    {
        using var response = await GetAsync($"/users/{userId}", AdminId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task OwnIdInAnotherCase_IsForeign()
    {
        using var response = await GetAsync($"/users/{UserId.ToString().ToUpperInvariant()}", UserId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("a.b")]
    [InlineData("a%20b")]
    [InlineData("%D0%B6")]
    public async Task MalformedUserId_Is400(string userId)
    {
        using var response = await GetAsync($"/users/{userId}", AdminId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", (await ProblemAsync(response)).Code);
    }

    [Fact]
    public async Task TooLongUserId_Is400()
    {
        using var ok = await GetAsync($"/users/{new string('a', 128)}", AdminId);
        using var tooLong = await GetAsync($"/users/{new string('a', 129)}", AdminId);

        Assert.Equal(HttpStatusCode.NotFound, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task Read_DoesNotChangeTheUser()
    {
        await using var before = NewDb();
        var updatedAt = (await before.Users.FindAsync(UserId))!.UpdatedAt;

        using var response = await GetAsync($"/users/{UserId}", AdminId);

        await using var after = NewDb();
        Assert.Equal(updatedAt, (await after.Users.FindAsync(UserId))!.UpdatedAt);
    }

    [Fact]
    public async Task Audit_ForeignReadAndDenial_WithoutPersonalData()
    {
        var target = await AddProfileAsync(UserStatus.Active, "Secret Name", "users/secret-key.webp");
        var email = await EmailOfAsync(target);

        using var read = await GetAsync($"/users/{target}", AdminId);
        using var denied = await GetAsync($"/users/{target}", UserId);
        using var missing = await GetAsync($"/users/{Guid.Empty}", AdminId);

        var logs = Api.Logs.Entries.ToList();
        Assert.Contains(logs, e => e.Contains("Profile read: profile foreign") && e.Contains(AdminId.ToString()) && e.Contains(target.ToString()) && e.Contains(": ok"));
        Assert.Contains(logs, e => e.Contains("Profile read: profile foreign") && e.Contains(": not_found"));
        var denial = Assert.Single(logs, e => e.Contains("Profile access denied"));
        Assert.Contains("users@read_any", denial);
        Assert.Contains("/users/{userId}", denial);
        Assert.DoesNotContain(target.ToString(), denial);

        foreach (var secret in new[] { email, "Secret Name", "secret-key", ApiFactory.PublicApiBaseUrl })
        {
            Assert.DoesNotContain(logs, e => e.Contains(secret, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task RateLimit_Foreign60_Self120_PerUser()
    {
        var target = await AddProfileAsync(UserStatus.Active);
        for (var i = 0; i < ProfileRateLimiting.ForeignPermitLimit; i++)
        {
            using var allowed = await GetAsync($"/users/{target}", AdminId);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var limited = await GetAsync($"/users/{target}/photo", AdminId);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Contains(Api.Logs.Entries, e => e.Contains("Rate limit rejected") && e.Contains(ProfileRateLimiting.PolicyName) && e.Contains(AdminId.ToString()));

        // Own reads have a separate, larger budget.
        for (var i = 0; i < ProfileRateLimiting.SelfPermitLimit; i++)
        {
            using var own = await GetAsync($"/users/{AdminId}", AdminId);
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        }

        using var ownLimited = await GetAsync($"/users/{AdminId}", AdminId);
        Assert.Equal(HttpStatusCode.TooManyRequests, ownLimited.StatusCode);

        // Another user is not affected.
        using var other = await GetAsync($"/users/{UserId}", UserId);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }
}
