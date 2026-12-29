using Amazon.S3;
using Amazon.S3.Model;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

/// <summary>An S3-compatible server (Adobe S3Mock) in a container.</summary>
public sealed class S3Fixture : IAsyncLifetime
{
    public const string Bucket = "test-photos";
    private const int Port = 9090;

    private readonly IContainer _container = new ContainerBuilder("adobe/s3mock:4.7.0")
        .WithEnvironment("COM_ADOBE_TESTING_S3MOCK_STORE_INITIAL_BUCKETS", Bucket)
        .WithPortBinding(Port, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(Port).ForPath("/")))
        .Build();

    public PhotoStorageOptions Options(string? serviceUrl = null) => new()
    {
        Provider = PhotoStorageProvider.S3,
        Bucket = Bucket,
        ServiceUrl = new Uri(serviceUrl ?? $"http://{_container.Hostname}:{_container.GetMappedPublicPort(Port)}"),
        AccessKey = "test",
        SecretKey = "test",
        ForcePathStyle = true,
    };

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

public sealed class S3PhotoStorageTests(S3Fixture s3) : IClassFixture<S3Fixture>
{
    private S3PhotoStorage Storage(string? serviceUrl = null) => new(
        PhotoStorageServiceCollectionExtensions.CreateS3Client(s3.Options(serviceUrl)), S3Fixture.Bucket, NullLogger<S3PhotoStorage>.Instance);

    private async Task<string> PutAsync(byte[] content)
    {
        var key = $"users/{Guid.NewGuid():N}/photo.webp";
        using var client = PhotoStorageServiceCollectionExtensions.CreateS3Client(s3.Options());
        await client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = S3Fixture.Bucket,
            Key = key,
            InputStream = new MemoryStream(content),
            ContentType = "image/webp",
        });
        return key;
    }

    [Fact]
    public async Task Read_ExistingObject_StreamsItsBytes()
    {
        var key = await PutAsync([7, 8, 9]);

        await using var result = await Storage().ReadAsync(key, CancellationToken.None);

        Assert.Equal(PhotoStorageStatus.Found, result.Status);
        Assert.Equal(3, result.Length);
        using var copy = new MemoryStream();
        await result.Content!.CopyToAsync(copy);
        Assert.Equal([7, 8, 9], copy.ToArray());
    }

    [Fact]
    public async Task Read_MissingObject_IsNotFound()
    {
        await using var result = await Storage().ReadAsync("users/none/photo.webp", CancellationToken.None);

        Assert.Equal(PhotoStorageStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task Delete_ReportsWhetherTheObjectExisted()
    {
        var key = await PutAsync([1]);
        var storage = Storage();

        Assert.Equal(PhotoStorageStatus.Found, await storage.DeleteAsync(key, CancellationToken.None));
        await using (var read = await storage.ReadAsync(key, CancellationToken.None))
        {
            Assert.Equal(PhotoStorageStatus.NotFound, read.Status);
        }

        Assert.Equal(PhotoStorageStatus.NotFound, await storage.DeleteAsync(key, CancellationToken.None));
    }

    [Fact]
    public async Task UnreachableServer_IsUnavailable()
    {
        var storage = Storage("http://127.0.0.1:9");

        await using var read = await storage.ReadAsync("users/a/photo.webp", CancellationToken.None);
        Assert.Equal(PhotoStorageStatus.Unavailable, read.Status);
        Assert.Equal(PhotoStorageStatus.Unavailable, await storage.DeleteAsync("users/a/photo.webp", CancellationToken.None));
    }

    [Fact]
    public async Task InvalidKey_IsRejected_WithoutCallingTheServer() =>
        await Assert.ThrowsAsync<ArgumentException>(() => Storage("http://127.0.0.1:9").ReadAsync("../x", CancellationToken.None));

    [Fact]
    public async Task Write_StoresTheObject_AndUnreachableServerIsFalse()
    {
        var key = $"users/{Guid.NewGuid():N}/photo.webp";

        Assert.True(await Storage().WriteAsync(key, new byte[] { 1, 2, 3, 4 }, CancellationToken.None));
        Assert.False(await Storage("http://127.0.0.1:9").WriteAsync(key, new byte[] { 1 }, CancellationToken.None));

        await using var read = await Storage().ReadAsync(key, CancellationToken.None);
        Assert.Equal(4, read.Length);
    }
}
