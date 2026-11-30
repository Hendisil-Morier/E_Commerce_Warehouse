using ECommerceWarehouse.Domain.Entities.Catalog;
using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Seller;

namespace ECommerceWarehouse.Domain.Entities.Promotion;

public class Voucher
{
    public long VoucherId { get; set; }
    public string Code { get; set; } = null!;
    public string Title { get; set; } = null!;
    public string Scope { get; set; } = "Platform"; // Platform, Shop
    public long? ShopId { get; set; }
    public string DiscountType { get; set; } = "FixedAmount"; // FixedAmount, Percentage
    public decimal DiscountValue { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal MinOrderAmount { get; set; }
    public int UsageLimit { get; set; } = 100;
    public int UsedCount { get; set; }
    public int PerUserLimit { get; set; } = 1;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime RowVersion { get; set; }

    public Shop? Shop { get; set; }
    public User CreatedByUser { get; set; } = null!;
    public ICollection<VoucherUsage> Usages { get; set; } = new List<VoucherUsage>();
}

public class VoucherUsage
{
    public long VoucherUsageId { get; set; }
    public long VoucherId { get; set; }
    public long OrderId { get; set; }
    public long? SellerOrderId { get; set; }
    public long CustomerId { get; set; }
    public decimal DiscountAmount { get; set; }
    public DateTime UsedAt { get; set; } = DateTime.UtcNow;

    public Voucher Voucher { get; set; } = null!;
    public ECommerceWarehouse.Domain.Entities.Order.Order Order { get; set; } = null!;
    public SellerOrder? SellerOrder { get; set; }
    public User Customer { get; set; } = null!;
}

public class FlashSale
{
    public long FlashSaleId { get; set; }
    public string Title { get; set; } = null!;
    public string? Description { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public User CreatedByUser { get; set; } = null!;
    public ICollection<FlashSaleItem> Items { get; set; } = new List<FlashSaleItem>();
}

public class FlashSaleItem
{
    public long FlashSaleItemId { get; set; }
    public long FlashSaleId { get; set; }
    public long VariantId { get; set; }
    public decimal SalePrice { get; set; }
    public int QuantityLimit { get; set; }
    public int SoldQuantity { get; set; }
    public int MaxPerCustomer { get; set; } = 2;
    public DateTime RowVersion { get; set; }

    public FlashSale FlashSale { get; set; } = null!;
    public ProductVariant Variant { get; set; } = null!;
}
