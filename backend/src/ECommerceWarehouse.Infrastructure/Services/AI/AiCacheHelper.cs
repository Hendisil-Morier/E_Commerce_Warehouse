using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ECommerceWarehouse.Infrastructure.Services.AI;

/// <summary>
/// Chuẩn hóa chuỗi, tạo khóa cache SHA-256 và khóa single-flight chống cache stampede.
/// </summary>
public static partial class AiCacheHelper
{
    private sealed class LockEntry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public int RefCount;
    }

    private static readonly Dictionary<string, LockEntry> KeyLocks = new(StringComparer.Ordinal);

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiWhitespaceRegex();

    public static string BuildCacheKey(string feature, string model, string rawKey)
    {
        var normalized = MultiWhitespaceRegex().Replace(rawKey.Trim().ToLowerInvariant(), " ");
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{feature}|{model}|{normalized}"));
        var hashHex = Convert.ToHexString(hashBytes).ToLowerInvariant();
        return $"ai:{feature.ToLowerInvariant()}:{hashHex[..24]}";
    }

    public static async Task<T> RunSingleFlightAsync<T>(
        string key,
        Func<Task<T>> action,
        CancellationToken cancellationToken)
    {
        LockEntry entry;
        lock (KeyLocks)
        {
            if (!KeyLocks.TryGetValue(key, out entry!))
            {
                entry = new LockEntry();
                KeyLocks[key] = entry;
            }
            entry.RefCount++;
        }

        var acquired = false;
        try
        {
            await entry.Gate.WaitAsync(cancellationToken);
            acquired = true;
            return await action();
        }
        finally
        {
            if (acquired)
            {
                entry.Gate.Release();
            }

            var shouldDispose = false;
            lock (KeyLocks)
            {
                entry.RefCount--;
                if (entry.RefCount == 0 && KeyLocks.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
                {
                    KeyLocks.Remove(key);
                    shouldDispose = true;
                }
            }

            if (shouldDispose)
            {
                entry.Gate.Dispose();
            }
        }
    }
}
