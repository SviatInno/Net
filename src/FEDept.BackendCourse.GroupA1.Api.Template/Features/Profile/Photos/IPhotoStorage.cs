using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;

public enum PhotoStorageStatus
{
    Found,
    NotFound,
    Unavailable,
}

/// <summary>
/// Storage of normalized profile photos by an opaque key. Keys, paths and bucket names never leave
/// the API. An invalid key is a programming error and throws <see cref="ArgumentException"/>.
/// </summary>
public interface IPhotoStorage
{
    /// <summary>The caller must dispose the result; the content is streamed, not buffered.</summary>
    Task<PhotoReadResult> ReadAsync(string key, CancellationToken cancellationToken);

    /// <summary><see cref="PhotoStorageStatus.Found"/> when the object existed and was deleted.</summary>
    Task<PhotoStorageStatus> DeleteAsync(string key, CancellationToken cancellationToken);

    /// <returns><c>false</c> when the storage is unavailable; the object may then be partly written.</returns>
    Task<bool> WriteAsync(string key, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);
}

public sealed class PhotoReadResult : IAsyncDisposable
{
    private readonly IDisposable? _owner;

    private PhotoReadResult(PhotoStorageStatus status, Stream? content, long? length, IDisposable? owner)
    {
        Status = status;
        Content = content;
        Length = length;
        _owner = owner;
    }

    public static PhotoReadResult NotFound { get; } = new(PhotoStorageStatus.NotFound, null, null, null);

    public static PhotoReadResult Unavailable { get; } = new(PhotoStorageStatus.Unavailable, null, null, null);

    public PhotoStorageStatus Status { get; }

    /// <summary>Set only when <see cref="Status"/> is <see cref="PhotoStorageStatus.Found"/>.</summary>
    public Stream? Content { get; }

    public long? Length { get; }

    public static PhotoReadResult Found(Stream content, long? length, IDisposable? owner = null) =>
        new(PhotoStorageStatus.Found, content, length, owner);

    public async ValueTask DisposeAsync()
    {
        if (Content is not null)
        {
            await Content.DisposeAsync();
        }

        _owner?.Dispose();
    }
}

/// <summary>Keys are relative, slash-separated, without empty or "." / ".." segments.</summary>
public static partial class PhotoKeys
{
    public const int MaxLength = 512;

    public static bool IsValid(string? key) =>
        key is { Length: > 0 and <= MaxLength }
        && KeyPattern().IsMatch(key)
        && key.Split('/').All(segment => segment is { Length: > 0 } and not "." and not "..");

    /// <summary>A new opaque key: 192 random bits, nothing about the user or the original file.</summary>
    public static string New() => $"photos/{Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24))}.webp";

    public static void EnsureValid(string key)
    {
        if (!IsValid(key))
        {
            throw new ArgumentException("Invalid photo key.", nameof(key));
        }
    }

    [GeneratedRegex("^[A-Za-z0-9._/-]+$")]
    private static partial Regex KeyPattern();
}
