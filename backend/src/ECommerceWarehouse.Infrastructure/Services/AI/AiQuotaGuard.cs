using ECommerceWarehouse.Domain.Exceptions;

namespace ECommerceWarehouse.Infrastructure.Services.AI;

/// <summary>
/// Lớp bảo vệ hạn mức toàn cục (Lớp 2) ngăn toàn hệ thống vượt trần RPM/RPD của Gemini Free Tier
/// và giới hạn số request đồng thời bắn ra Google.
/// </summary>
public sealed class AiQuotaGuard : IDisposable
{
    private readonly GeminiOptions _options;
    private readonly SemaphoreSlim _concurrencySemaphore;
    private readonly object _quotaLock = new();
    private readonly Queue<DateTimeOffset> _minuteWindow = new();
    private readonly TimeProvider _timeProvider;

    private DateOnly _currentUtcDay;
    private int _dailyCount;

    public AiQuotaGuard(GeminiOptions options, TimeProvider? timeProvider = null)
    {
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
        var maxConcurrent = Math.Max(1, options.MaxConcurrentRequests);
        _concurrencySemaphore = new SemaphoreSlim(maxConcurrent, maxConcurrent);
        _currentUtcDay = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
    }

    public async Task<IDisposable> AcquireAsync(CancellationToken cancellationToken = default)
    {
        var acquired = await _concurrencySemaphore.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        if (!acquired)
        {
            throw BusinessException.AiRateLimited(
                "Hệ thống AI đang xử lý nhiều yêu cầu đồng thời, vui lòng thử lại sau vài giây.");
        }

        try
        {
            CheckAndReserveQuota();
            return new Lease(_concurrencySemaphore);
        }
        catch
        {
            _concurrencySemaphore.Release();
            throw;
        }
    }

    private void CheckAndReserveQuota()
    {
        var now = _timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var windowStart = now.AddMinutes(-1);

        lock (_quotaLock)
        {
            if (today != _currentUtcDay)
            {
                _currentUtcDay = today;
                _dailyCount = 0;
            }

            while (_minuteWindow.Count > 0 && _minuteWindow.Peek() <= windowStart)
            {
                _minuteWindow.Dequeue();
            }

            if (_options.MaxRequestsPerDayGlobal > 0 && _dailyCount >= _options.MaxRequestsPerDayGlobal)
            {
                throw BusinessException.AiRateLimited(
                    "Hệ thống đã đạt hạn mức AI miễn phí trong ngày, vui lòng thử lại vào ngày mai.");
            }

            if (_options.MaxRequestsPerMinuteGlobal > 0 && _minuteWindow.Count >= _options.MaxRequestsPerMinuteGlobal)
            {
                throw BusinessException.AiRateLimited(
                    "Trợ lý AI đang bận (chạm ngưỡng yêu cầu/phút), vui lòng thử lại sau ít giây.");
            }

            _minuteWindow.Enqueue(now);
            _dailyCount++;
        }
    }

    public void Dispose()
    {
        _concurrencySemaphore.Dispose();
    }

    private sealed class Lease : IDisposable
    {
        private readonly SemaphoreSlim _semaphore;
        private int _released;

        public Lease(SemaphoreSlim semaphore)
        {
            _semaphore = semaphore;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                _semaphore.Release();
            }
        }
    }
}
