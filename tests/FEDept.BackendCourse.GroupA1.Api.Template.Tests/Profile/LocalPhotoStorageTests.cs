using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

public sealed class LocalPhotoStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "photos-" + Guid.NewGuid().ToString("N"));
    private readonly LocalPhotoStorage _storage;

    public LocalPhotoStorageTests() => _storage = new LocalPhotoStorage(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            Directory.Delete(_root, recursive: true);
        }
    }

    private void Put(string key, byte[] content)
    {
        var path = Path.Combine(_root, key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
    }

    [Fact]
    public async Task Read_ExistingObject_StreamsItsBytes()
    {
        Put("users/a/photo.webp", [1, 2, 3]);

        await using var result = await _storage.ReadAsync("users/a/photo.webp", CancellationToken.None);

        Assert.Equal(PhotoStorageStatus.Found, result.Status);
        Assert.Equal(3, result.Length);
        using var copy = new MemoryStream();
        await result.Content!.CopyToAsync(copy);
        Assert.Equal([1, 2, 3], copy.ToArray());
    }

    [Theory]
    [InlineData("missing.webp")]
    [InlineData("no-such-folder/missing.webp")]
    public async Task Read_MissingObject_IsNotFound(string key)
    {
        await using var result = await _storage.ReadAsync(key, CancellationToken.None);

        Assert.Equal(PhotoStorageStatus.NotFound, result.Status);
        Assert.Null(result.Content);
    }

    [Fact]
    public async Task Read_UnreadableObject_IsUnavailable()
    {
        Put("locked.webp", [1]);
        File.SetUnixFileMode(Path.Combine(_root, "locked.webp"), UnixFileMode.None);

        await using var result = await _storage.ReadAsync("locked.webp", CancellationToken.None);

        Assert.Equal(PhotoStorageStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task Delete_ReportsWhetherTheObjectExisted()
    {
        Put("a.webp", [1]);

        Assert.Equal(PhotoStorageStatus.Found, await _storage.DeleteAsync("a.webp", CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(_root, "a.webp")));
        Assert.Equal(PhotoStorageStatus.NotFound, await _storage.DeleteAsync("a.webp", CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../outside.webp")]
    [InlineData("a/../../outside.webp")]
    [InlineData("/etc/passwd")]
    [InlineData("a//b")]
    [InlineData("a/./b")]
    [InlineData("a\\b")]
    [InlineData("a b")]
    public async Task InvalidKey_IsRejected(string key)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _storage.ReadAsync(key, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => _storage.DeleteAsync(key, CancellationToken.None));
    }

    [Fact]
    public async Task Write_CreatesTheObject_ThatCanBeReadBack()
    {
        Assert.True(await _storage.WriteAsync("photos/new.webp", new byte[] { 4, 5 }, CancellationToken.None));

        await using var read = await _storage.ReadAsync("photos/new.webp", CancellationToken.None);
        Assert.Equal(PhotoStorageStatus.Found, read.Status);
        Assert.Equal(2, read.Length);
    }

    [Fact]
    public async Task Write_IntoAnUnwritableFolder_IsFalse()
    {
        Directory.CreateDirectory(Path.Combine(_root, "locked"));
        File.SetUnixFileMode(Path.Combine(_root, "locked"), UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.False(await _storage.WriteAsync("locked/new.webp", new byte[] { 1 }, CancellationToken.None));
        }
        finally
        {
            File.SetUnixFileMode(Path.Combine(_root, "locked"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
