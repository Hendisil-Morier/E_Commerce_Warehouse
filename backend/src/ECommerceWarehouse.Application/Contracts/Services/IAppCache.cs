namespace ECommerceWarehouse.Application.Contracts.Services;

/// <summary>
/// Lớp trừu tượng cache bộ nhớ dùng chung cho tầng Application (tránh phụ thuộc trực tiếp IMemoryCache).
/// </summary>
public interface IAppCache
{
    bool TryGetValue<T>(string key, out T? value);
    void Set<T>(string key, T value, TimeSpan ttl);
    void Remove(string key);
    Task<T> GetOrCreateAsync<T>(string key, TimeSpan ttl, Func<CancellationToken, Task<T>> factory, CancellationToken cancellationToken = default);
}
