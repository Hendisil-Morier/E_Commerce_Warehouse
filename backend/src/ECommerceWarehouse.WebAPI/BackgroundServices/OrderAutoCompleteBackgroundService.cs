using ECommerceWarehouse.Application.Services;

namespace ECommerceWarehouse.WebAPI.BackgroundServices;

/// <summary>
/// Tự động chuyển các đơn con đã giao (Delivered) quá số ngày cấu hình (Order:AutoCompleteDays) sang Completed.
/// </summary>
public class OrderAutoCompleteBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<OrderAutoCompleteBackgroundService> _logger;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);

    public OrderAutoCompleteBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<OrderAutoCompleteBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var orderService = scope.ServiceProvider.GetRequiredService<IOrderService>();
                var count = await orderService.AutoCompleteDeliveredOrdersAsync(stoppingToken);
                if (count > 0)
                {
                    _logger.LogInformation("Auto-completed {Count} delivered seller orders.", count);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while auto-completing delivered orders.");
            }

            try
            {
                await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
