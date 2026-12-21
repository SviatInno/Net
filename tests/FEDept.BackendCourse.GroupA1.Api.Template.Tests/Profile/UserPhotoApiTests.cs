using System.Net;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

/// <summary>GET /users/{userId}/photo with the in-memory photo storage.</summary>
[Collection(PostgresCollection.Name)]
public sealed class UserPhotoApiTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    private static readonly byte[] Webp = [0x52, 0x49, 0x46, 0x46, 1, 2, 3];

    private async Task<Guid> AddUserWithPhotoKeyAsync(UserStatus status, string? photoKey, Guid? existing = null)
    {
        var id = existing ?? await AddUserAsync(status);
        await using var db = NewDb();
        var user = await db.Users.FindAsync(id);
        user!.PhotoKey = photoKey;
        await db.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task OwnPhoto_IsStreamedWithSafeHeaders()
    {
        Api.Photos.Put("users/own.webp", Webp);
        await AddUserWithPhotoKeyAsync(UserStatus.Active, "users/own.webp", UserId);

        using var response = await GetAsync($"/users/{UserId}/photo", UserId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Webp, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/webp", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Webp.Length, response.Content.Headers.ContentLength);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.Equal(TimeSpan.FromSeconds(300), response.Headers.CacheControl?.MaxAge);
    }

    [Fact]
    public async Task ForeignPhoto_NeedsReadAny()
    {
        Api.Photos.Put("users/t.webp", Webp);
        var target = await AddUserWithPhotoKeyAsync(UserStatus.Active, "users/t.webp");

        using var denied = await GetAsync($"/users/{target}/photo", UserId);
        using var allowed = await GetAsync($"/users/{target}/photo", AdminId);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(1, Api.Photos.Reads);
        Assert.Contains(Api.Logs.Entries, e => e.Contains("Profile read: photo foreign") && e.Contains(": ok"));
    }

    [Theory]
    [InlineData(UserStatus.Active, null)]
    [InlineData(UserStatus.Deleting, "users/d.webp")]
    [InlineData(UserStatus.Deleted, "users/d.webp")]
    public async Task NoVisiblePhoto_Is404_WithoutReadingTheStorage(UserStatus status, string? photoKey)
    {
        Api.Photos.Put("users/d.webp", Webp);
        var target = await AddUserWithPhotoKeyAsync(status, photoKey);

        using var response = await GetAsync($"/users/{target}/photo", AdminId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, Api.Photos.Reads);
    }

    [Fact]
    public async Task MissingUser_Is404_WithoutReadingTheStorage()
    {
        using var response = await GetAsync($"/users/{Guid.NewGuid()}/photo", AdminId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, Api.Photos.Reads);
    }

    [Fact]
    public async Task KeyWithoutObject_Is503_AndIsReported()
    {
        await AddUserWithPhotoKeyAsync(UserStatus.Active, "users/lost-object.webp", UserId);

        using var response = await GetAsync($"/users/{UserId}/photo", UserId);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("service_unavailable", (await ProblemAsync(response)).Code);
        Assert.DoesNotContain("lost-object", await response.Content.ReadAsStringAsync());
        Assert.Contains(Api.Logs.Entries, e => e.Contains("Photo object missing") && e.Contains(UserId.ToString()));
        Assert.DoesNotContain(Api.Logs.Entries, e => e.Contains("lost-object"));
    }

    [Fact]
    public async Task StorageUnavailable_Is503()
    {
        Api.Photos.Put("users/own.webp", Webp);
        await AddUserWithPhotoKeyAsync(UserStatus.Active, "users/own.webp", UserId);
        Api.Photos.Unavailable = true;

        using var response = await GetAsync($"/users/{UserId}/photo", UserId);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains(Api.Logs.Entries, e => e.Contains("Profile read unavailable: photo storage"));
    }

    [Fact]
    public async Task WithoutSessionOrRead_IsRejected()
    {
        var noRoles = await AddUserAsync(UserStatus.Active);

        using var anonymous = await SendAsync(HttpMethod.Get, $"/users/{UserId}/photo", anonymous: true);
        using var noRead = await GetAsync($"/users/{noRoles}/photo", noRoles);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noRead.StatusCode);
        Assert.Equal(0, Api.Photos.Reads);
    }

    [Fact]
    public async Task MalformedUserId_Is400()
    {
        using var response = await GetAsync("/users/a.b/photo", AdminId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
