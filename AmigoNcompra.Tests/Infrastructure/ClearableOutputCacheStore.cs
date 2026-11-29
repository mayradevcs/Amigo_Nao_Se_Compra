using System.Collections.Concurrent;
using Microsoft.AspNetCore.OutputCaching;

namespace AmigoNcompra.Tests.Infrastructure;

public sealed class ClearableOutputCacheStore : IOutputCacheStore
{
    private readonly ConcurrentDictionary<string, byte[]> _entries = new(StringComparer.Ordinal);

    public ValueTask EvictByTagAsync(string tag, CancellationToken cancellationToken)
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(_entries.TryGetValue(key, out var value) ? value : null);
    }

    public ValueTask SetAsync(string key, byte[] value, string[]? tags, TimeSpan validFor, CancellationToken cancellationToken)
    {
        _entries[key] = value;
        return ValueTask.CompletedTask;
    }

    public void Clear() => _entries.Clear();
}
