using ECommerceWarehouse.Application.Contracts.Services;
using Microsoft.Extensions.Caching.Memory;

namespace ECommerceWarehouse.Infrastructure.Services.AI;

public sealed class MemoryAppCache : IAppCache
{
    private readonly IMemoryCache _memoryCache;

    public MemoryAppCache(IMemoryCache memoryCache)
    {
        _memoryCache = memoryCache;
    }

    public bool TryGetValue<T>(string key, out T? value)
    {
        if (_memoryCache.TryGetValue(key, out var raw) && raw is T typed)
        {
            value = typed;
            return true;
        }

        value = default;
        return false;
    }

    public void Set<T>(string key, T value, TimeSpan ttl)
    {
        _memoryCache.Set(key, value, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ttl
        });
    }

    public void Remove(string key)
    {
        _memoryCache.Remove(key);
    }

    public async Task<T> GetOrCreateAsync<T>(
        string key,
        TimeSpan ttl,
        Func<CancellationToken, Task<T>> factory,
        CancellationToken cancellationToken = default)
    {
        if (TryGetValue<T>(key, out var cached) && cached is not null)
        {
            return cached;
        }

        return await AiCacheHelper.RunSingleFlightAsync(key, async () =>
        {
            if (TryGetValue<T>(key, out var secondCheck) && secondCheck is not null)
            {
                return secondCheck;
            }

            var created = await factory(cancellationToken);
            Set(key, created, ttl);
            return created;
        }, cancellationToken);
    }
}
