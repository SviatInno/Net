using System.Collections.Concurrent;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Infrastructure;

/// <summary>Photo storage for API tests: objects in memory, and a switch to simulate an outage.</summary>
public sealed class InMemoryPhotoStorage : IPhotoStorage
{
    private readonly ConcurrentDictionary<string, byte[]> _objects = new(StringComparer.Ordinal);

    public bool Unavailable { get; set; }

    /// <summary>Only writes fail (reads and deletes still work).</summary>
    public bool WritesFail { get; set; }

    public IReadOnlyCollection<string> Keys => _objects.Keys.ToList();

    public byte[] Get(string key) => _objects[key];

    public int Reads => _reads;

    private int _reads;

    public void Put(string key, byte[] content) => _objects[key] = content;

    public bool Contains(string key) => _objects.ContainsKey(key);

    public Task<PhotoReadResult> ReadAsync(string key, CancellationToken cancellationToken)
    {
        PhotoKeys.EnsureValid(key);
        Interlocked.Increment(ref _reads);
        if (Unavailable)
        {
            return Task.FromResult(PhotoReadResult.Unavailable);
        }

        return Task.FromResult(_objects.TryGetValue(key, out var content)
            ? PhotoReadResult.Found(new MemoryStream(content, writable: false), content.Length)
            : PhotoReadResult.NotFound);
    }

    public Task<PhotoStorageStatus> DeleteAsync(string key, CancellationToken cancellationToken)
    {
        PhotoKeys.EnsureValid(key);
        if (Unavailable)
        {
            return Task.FromResult(PhotoStorageStatus.Unavailable);
        }

        return Task.FromResult(_objects.TryRemove(key, out _) ? PhotoStorageStatus.Found : PhotoStorageStatus.NotFound);
    }

    public Task<bool> WriteAsync(string key, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        PhotoKeys.EnsureValid(key);
        if (Unavailable || WritesFail)
        {
            return Task.FromResult(false);
        }

        _objects[key] = content.ToArray();
        return Task.FromResult(true);
    }
}
