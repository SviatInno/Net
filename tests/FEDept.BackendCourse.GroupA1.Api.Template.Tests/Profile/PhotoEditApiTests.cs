using System.Net;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;
using FEDept.BackendCourse.GroupA1.Api.Template.Tests.Rbac;
using FEDept.BackendCourse.GroupA1.Api.Template.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

/// <summary>PUT and DELETE /users/{userId}/photo with the in-memory storage, and the cleanup worker.</summary>
[Collection(PostgresCollection.Name)]
public sealed class PhotoEditApiTests(PostgresFixture postgres) : RbacAdminApiTestBase(postgres)
{
    private Task<HttpResponseMessage> UploadAsync(Guid target, HttpContent content, Guid actor) =>
        SendContentAsync(HttpMethod.Put, $"/users/{target}/photo", content, actor);

    private Task<HttpResponseMessage> UploadPngAsync(Guid target, Guid actor) =>
        UploadAsync(target, TestImages.Form(TestImages.Png(300, 200), "image/png"), actor);

    private async Task<User> UserAsync(Guid id)
    {
        await using var db = NewDb();
        return await db.Users.AsNoTracking().SingleAsync(u => u.Id == id);
    }

    private async Task<List<StorageCleanupJob>> JobsAsync()
    {
        await using var db = NewDb();
        return await db.StorageCleanupJobs.AsNoTracking().OrderBy(j => j.CreatedAt).ToListAsync();
    }

    private async Task<int> RunCleanupAsync()
    {
        await using var scope = Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<StorageCleanupWorker>().RunOnceAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Upload_StoresANormalizedWebpUnderAnOpaqueKey()
    {
        using var response = await UploadAsync(UserId, TestImages.Form(TestImages.Jpeg(2000, 1000), "image/jpeg", fileName: "holiday.jpg"), UserId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        var key = (await UserAsync(UserId)).PhotoKey!;
        Assert.Contains($"/users/{UserId}/photo", body);
        Assert.DoesNotContain(key, body);
        Assert.DoesNotContain(UserId.ToString(), key);
        Assert.DoesNotContain("holiday", key);
        Assert.Equal((1024, 512), TestImages.SizeOf(Api.Photos.Get(key)));
        Assert.Empty(await JobsAsync());
        Assert.DoesNotContain(Api.Logs.Entries, e => e.Contains(key) || e.Contains("holiday"));

        using var read = await GetAsync($"/users/{UserId}/photo", UserId);
        Assert.Equal("image/webp", read.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Replacing_QueuesTheOldObject_AndTheWorkerDeletesIt()
    {
        using (var first = await UploadPngAsync(UserId, UserId))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        var oldKey = (await UserAsync(UserId)).PhotoKey!;
        using var second = await UploadPngAsync(UserId, UserId);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var job = Assert.Single(await JobsAsync());
        Assert.Equal((StorageCleanupReason.PhotoReplaced, oldKey), (job.Reason, job.ObjectKey));
        Assert.Equal(1, await RunCleanupAsync());
        Assert.False(Api.Photos.Contains(oldKey));
        Assert.True(Api.Photos.Contains((await UserAsync(UserId)).PhotoKey!));
        Assert.Equal(StorageCleanupStatus.Done, (await JobsAsync()).Single().Status);
    }

    [Fact]
    public async Task Clear_Returns204_UnlinksAtOnce_AndQueuesTheObject()
    {
        using (var uploaded = await UploadPngAsync(UserId, UserId))
        {
            Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        }

        var key = (await UserAsync(UserId)).PhotoKey!;
        Api.Photos.Unavailable = true;

        using var cleared = await SendAsync(HttpMethod.Delete, $"/users/{UserId}/photo", actor: UserId);

        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        Assert.Null((await UserAsync(UserId)).PhotoKey);
        Assert.Equal(StorageCleanupReason.PhotoCleared, Assert.Single(await JobsAsync()).Reason);

        // The storage outage does not bring the link back; the worker retries later.
        await RunCleanupAsync();
        Assert.Equal(1, (await JobsAsync()).Single().Attempts);
        Api.Photos.Unavailable = false;
        Api.Time.Advance(StorageCleanupJob.RetryDelay);
        await RunCleanupAsync();
        Assert.False(Api.Photos.Contains(key));
    }

    [Fact]
    public async Task ClearWithoutAPhoto_Is204_WithoutChanges()
    {
        var before = await UserAsync(UserId);

        using var response = await SendAsync(HttpMethod.Delete, $"/users/{UserId}/photo", actor: UserId);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(before.UpdatedAt, (await UserAsync(UserId)).UpdatedAt);
        Assert.Empty(await JobsAsync());
    }

    [Fact]
    public async Task ForeignTarget_NeedsUpdateAny_BeforeTheBodyIsRead()
    {
        using var denied = await UploadPngAsync(AdminId, UserId);
        using var deniedClear = await SendAsync(HttpMethod.Delete, $"/users/{AdminId}/photo", actor: UserId);
        using var allowed = await UploadPngAsync(UserId, AdminId);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deniedClear.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Single(Api.Photos.Keys);
    }

    [Theory]
    [InlineData(UserStatus.Pending)]
    [InlineData(UserStatus.Deleting)]
    [InlineData(UserStatus.Deleted)]
    public async Task TargetsOutsideActiveAndBlocked_Are409_WithoutStoringAnything(UserStatus status)
    {
        var target = await AddUserAsync(status);

        using var upload = await UploadPngAsync(target, AdminId);
        using var clear = await SendAsync(HttpMethod.Delete, $"/users/{target}/photo", actor: AdminId);

        Assert.Equal(HttpStatusCode.Conflict, upload.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, clear.StatusCode);
        Assert.Empty(Api.Photos.Keys);
    }

    [Fact]
    public async Task BlockedTarget_CanStillBeChangedByAnAdmin()
    {
        var target = await AddUserAsync(UserStatus.Blocked);

        using var response = await UploadPngAsync(target, AdminId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task FileOver5MiB_Is413()
    {
        var content = new byte[PhotoUploadReader.MaxFileBytes + 1];
        TestImages.Png(100, 100).CopyTo(content, 0);

        using var response = await UploadAsync(UserId, TestImages.Form(content, "image/png"), UserId);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task UnsupportedOrMismatchedType_Is415()
    {
        using var gif = await UploadAsync(UserId, TestImages.Form("GIF89a......"u8.ToArray(), "image/gif"), UserId);
        using var mismatch = await UploadAsync(UserId, TestImages.Form(TestImages.Png(100, 100), "image/jpeg"), UserId);
        using var notMultipart = await SendContentAsync(HttpMethod.Put, $"/users/{UserId}/photo", new ByteArrayContent(TestImages.Png(100, 100)), UserId);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, gif.StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, mismatch.StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notMultipart.StatusCode);
    }

    [Fact]
    public async Task InvalidMultipartOrImage_Is400()
    {
        var twoFiles = TestImages.Form(TestImages.Png(100, 100), "image/png");
        var second = new ByteArrayContent(TestImages.Png(100, 100));
        second.Headers.ContentType = new("image/png");
        twoFiles.Add(second, "file", "b.png");
        var extraField = TestImages.Form(TestImages.Png(100, 100), "image/png");
        extraField.Add(new StringContent("x"), "caption");

        using var multiple = await UploadAsync(UserId, twoFiles, UserId);
        using var extra = await UploadAsync(UserId, extraField, UserId);
        using var wrongName = await UploadAsync(UserId, TestImages.Form(TestImages.Png(100, 100), "image/png", name: "photo"), UserId);
        using var animated = await UploadAsync(UserId, TestImages.Form(TestImages.AnimatedWebp(100, 100), "image/webp"), UserId);
        using var tiny = await UploadAsync(UserId, TestImages.Form(TestImages.Png(10, 10), "image/png"), UserId);

        Assert.All([multiple, extra, wrongName, animated, tiny], r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        Assert.Empty(Api.Photos.Keys);
    }

    [Fact]
    public async Task StorageWriteFailure_Is503_AndTheProfileStaysAsItWas()
    {
        Api.Photos.WritesFail = true;

        using var response = await UploadPngAsync(UserId, UserId);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null((await UserAsync(UserId)).PhotoKey);
        Assert.Equal(StorageCleanupReason.UploadUnconfirmed, Assert.Single(await JobsAsync()).Reason);
    }

    [Fact]
    public async Task UnconfirmedUploads_AreDeletedAfterAnHour_ButNeverAReferencedKey()
    {
        Api.Photos.Put("photos/orphan.webp", [1]);
        Api.Photos.Put("photos/in-use.webp", [2]);
        await using (var db = NewDb())
        {
            var user = await db.Users.SingleAsync(u => u.Id == UserId);
            user.PhotoKey = "photos/in-use.webp";
            db.StorageCleanupJobs.AddRange(
                StorageCleanupJob.Queue("photos/orphan.webp", StorageCleanupReason.UploadUnconfirmed, Api.Time.GetUtcNow()),
                StorageCleanupJob.Queue("photos/in-use.webp", StorageCleanupReason.UploadUnconfirmed, Api.Time.GetUtcNow()));
            await db.SaveChangesAsync();
        }

        Assert.Equal(0, await RunCleanupAsync());
        Api.Time.Advance(StorageCleanupJob.UnconfirmedUploadAge);

        Assert.Equal(2, await RunCleanupAsync());
        Assert.False(Api.Photos.Contains("photos/orphan.webp"));
        Assert.True(Api.Photos.Contains("photos/in-use.webp"));
        Assert.Contains(Api.Logs.Entries, e => e.Contains("result in_use"));
    }

    [Fact]
    public async Task Cleanup_TreatsNotFoundAsDone_AndFailsAfterFiveAttempts()
    {
        await using (var db = NewDb())
        {
            db.StorageCleanupJobs.Add(StorageCleanupJob.Queue("photos/gone.webp", StorageCleanupReason.PhotoCleared, Api.Time.GetUtcNow()));
            await db.SaveChangesAsync();
        }

        await RunCleanupAsync();
        Assert.Equal(StorageCleanupStatus.Done, (await JobsAsync()).Single(j => j.ObjectKey == "photos/gone.webp").Status);

        await using (var db = NewDb())
        {
            db.StorageCleanupJobs.Add(StorageCleanupJob.Queue("photos/stuck-2.webp", StorageCleanupReason.PhotoReplaced, Api.Time.GetUtcNow()));
            await db.SaveChangesAsync();
        }

        Api.Photos.Unavailable = true;
        for (var attempt = 1; attempt <= StorageCleanupJob.MaxAttempts; attempt++)
        {
            await RunCleanupAsync();
            Api.Time.Advance(StorageCleanupJob.RetryDelay);
        }

        var stuck = (await JobsAsync()).Single(j => j.ObjectKey == "photos/stuck-2.webp");
        Assert.Equal((StorageCleanupStatus.Failed, StorageCleanupJob.MaxAttempts), (stuck.Status, stuck.Attempts));
        Assert.Contains(Api.Logs.Entries, e => e.Contains("Storage cleanup failed") && e.Contains(stuck.Id.ToString()));
        Assert.DoesNotContain(Api.Logs.Entries, e => e.Contains("stuck-2"));
        Assert.Equal(0, await RunCleanupAsync());
    }
}
