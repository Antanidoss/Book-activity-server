using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Cache;

public interface ICachedImages
{
    int ImageBytes
    {
        get;
    }
}

public enum CatalogPart
{
    Categories,
    Authors,
    Details,
    Thumbnail,
    Tags,
    TagSuggestions,
    BookCount,
    ReaderCount,
    Rating,
    LibraryPicks,
    LibraryPage,
    Shelves,
    Diary,
    DiarySessions,
    ReadingStatistics
}

public sealed class CatalogCache : IDisposable
{
    private readonly MemoryCache _entries = new(new MemoryCacheOptions { SizeLimit = 4096 });
    private readonly Dictionary<(CatalogPart Part, object Id), TaskCompletionSource> _loading = new();
    private readonly Lock _gate = new();

    public Task<T> GetForUserAsync<T>(CatalogPart part, Guid userId, object request, TimeSpan ttl,
        Func<Task<T>> load, CancellationToken ct)
    {
        // Removing the owner's token invalidates every filter and page, including loads still in flight.
        object token;
        lock (_gate)
        {
            token = _entries.GetOrCreate((part, (object)userId), entry =>
            {
                entry.SetSize(1).SetAbsoluteExpiration(ttl);
                return new object();
            });
        }

        return GetAsync(part, (token, request), ttl, load, ct);
    }

    public async Task<T> GetAsync<T>(CatalogPart part, object id, TimeSpan ttl, Func<Task<T>> load,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_entries.TryGetValue((part, id), out T cached))
        {
            return cached;
        }

        var result = await GetManyAsync<object, T>(part, [id], ttl,
            async _ => new Dictionary<object, T> { [id] = await load() }, ct);
        return result[id];
    }

    public async Task<Dictionary<TKey, T>> GetManyAsync<TKey, T>(CatalogPart part, IReadOnlyCollection<TKey> ids,
        TimeSpan ttl, Func<TKey[], Task<Dictionary<TKey, T>>> load, CancellationToken ct)
    {
        var result = new Dictionary<TKey, T>();
        var remaining = ids.Distinct().ToArray();
        while (remaining.Length > 0)
        {
            ct.ThrowIfCancellationRequested();
            var owned = new List<TKey>();
            var waiting = new Dictionary<TKey, Task>();
            var batch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                foreach (var id in remaining)
                {
                    var key = (part, (object)id);
                    if (_entries.TryGetValue(key, out T value))
                    {
                        result[id] = value;
                    }
                    else if (_loading.TryGetValue(key, out var other))
                    {
                        waiting[id] = other.Task;
                    }
                    else
                    {
                        _loading.Add(key, batch);
                        owned.Add(id);
                    }
                }
            }

            if (owned.Count > 0)
            {
                try
                {
                    var values = await load(owned.ToArray());
                    lock (_gate)
                    {
                        foreach (var id in owned)
                        {
                            var key = (part, (object)id);
                            // A commit during the query detaches the old load from the cache.
                            if (values.TryGetValue(id, out var value))
                            {
                                result[id] = value;
                                if (_loading.GetValueOrDefault(key) == batch &&
                                    (part != CatalogPart.Thumbnail || value != null))
                                {
                                    // Include inline previews in the same 32 MiB image budget as thumbnails.
                                    const int slotBytes = 8 * 1024;
                                    var bytes = (value as ICachedImages)?.ImageBytes ?? 0;
                                    var size = Math.Max(1, (bytes + slotBytes - 1) / slotBytes);
                                    _entries.Set(key, value, new MemoryCacheEntryOptions()
                                        .SetSize(size).SetAbsoluteExpiration(ttl));
                                }
                            }
                        }
                    }
                }
                finally
                {
                    lock (_gate)
                    {
                        foreach (var id in owned)
                        {
                            var key = (part, (object)id);
                            if (_loading.GetValueOrDefault(key) == batch)
                            {
                                _loading.Remove(key);
                            }
                        }
                    }

                    batch.SetResult();
                }
            }

            await Task.WhenAll(waiting.Values).WaitAsync(ct);
            remaining = waiting.Keys.ToArray();
        }

        return result;
    }

    public void Remove(CatalogPart part, object id)
    {
        lock (_gate)
        {
            _entries.Remove((part, id));
            _loading.Remove((part, id));
        }
    }

    public void Clear(CatalogPart part)
    {
        lock (_gate)
        {
            foreach (var key in _entries.Keys.Cast<(CatalogPart Part, object Id)>().Where(k => k.Part == part))
            {
                _entries.Remove(key);
            }

            foreach (var key in _loading.Keys.Where(k => k.Part == part).ToArray())
            {
                _loading.Remove(key);
            }
        }
    }

    public void Dispose() => _entries.Dispose();
}
