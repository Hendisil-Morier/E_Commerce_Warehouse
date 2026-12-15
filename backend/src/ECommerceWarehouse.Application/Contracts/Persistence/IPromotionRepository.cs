using ECommerceWarehouse.Application.DTOs.Promotion;
using ECommerceWarehouse.Domain.Entities.Promotion;

namespace ECommerceWarehouse.Application.Contracts.Persistence;

public interface IPromotionRepository
{
    // Vouchers
    Task<List<VoucherDto>> GetAvailableVouchersAsync(long? shopId, string? scope, DateTime utcNow, CancellationToken cancellationToken = default);
    Task<List<VoucherDto>> GetAllVouchersAsync(string? scope, long? shopId, CancellationToken cancellationToken = default);
    Task<List<VoucherDto>> GetSellerVouchersAsync(long sellerId, CancellationToken cancellationToken = default);
    Task<Voucher?> GetVoucherByCodeAsync(string code, CancellationToken cancellationToken = default);
    Task<Voucher?> GetVoucherByIdAsync(long voucherId, CancellationToken cancellationToken = default);
    Task<bool> VoucherCodeExistsAsync(string code, CancellationToken cancellationToken = default);
    Task<int> CountCustomerVoucherUsagesAsync(long voucherId, long customerId, CancellationToken cancellationToken = default);
    Task AddVoucherAsync(Voucher voucher, CancellationToken cancellationToken = default);
    Task AddVoucherUsageAsync(VoucherUsage usage, CancellationToken cancellationToken = default);
    Task<List<VoucherUsage>> GetVoucherUsagesByOrderIdAsync(long orderId, CancellationToken cancellationToken = default);
    void RemoveVoucherUsages(IEnumerable<VoucherUsage> usages);
    Task<bool> TryConsumeVoucherAtomicAsync(long voucherId, CancellationToken cancellationToken = default);
    Task ReleaseVoucherAtomicAsync(long voucherId, CancellationToken cancellationToken = default);
    Task<bool> ShopBelongsToSellerAsync(long shopId, long sellerId, CancellationToken cancellationToken = default);

    // Flash Sales
    Task<List<FlashSaleDto>> GetPublicFlashSalesAsync(DateTime utcNow, CancellationToken cancellationToken = default);
    Task<List<FlashSaleDto>> GetAllFlashSalesAsync(DateTime utcNow, CancellationToken cancellationToken = default);
    Task<FlashSale?> GetFlashSaleByIdAsync(long flashSaleId, CancellationToken cancellationToken = default);
    Task AddFlashSaleAsync(FlashSale flashSale, CancellationToken cancellationToken = default);
    Task<Dictionary<long, ActiveFlashSaleDeal>> GetActiveFlashSaleDealsAsync(IReadOnlyCollection<long> variantIds, DateTime utcNow, CancellationToken cancellationToken = default);
    Task<bool> TryConsumeFlashSaleItemAtomicAsync(long flashSaleItemId, int quantity, CancellationToken cancellationToken = default);
    Task ReleaseFlashSaleItemsForOrderItemsAsync(
        DateTime orderCreatedAtUtc,
        IReadOnlyList<(long VariantId, decimal UnitPrice, int Quantity)> items,
        CancellationToken cancellationToken = default);
}
