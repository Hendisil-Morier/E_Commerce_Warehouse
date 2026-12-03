using FluentValidation;

namespace ECommerceWarehouse.Application.DTOs.Promotion;

public class VoucherDto
{
    public long VoucherId { get; set; }
    public string Code { get; set; } = null!;
    public string Title { get; set; } = null!;
    public string Scope { get; set; } = null!; // Platform, Shop
    public long? ShopId { get; set; }
    public string? ShopName { get; set; }
    public string DiscountType { get; set; } = null!; // FixedAmount, Percentage
    public decimal DiscountValue { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal MinOrderAmount { get; set; }
    public int UsageLimit { get; set; }
    public int UsedCount { get; set; }
    public int PerUserLimit { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CreateVoucherRequestDto
{
    public string Code { get; set; } = null!;
    public string Title { get; set; } = null!;
    public long? ShopId { get; set; }
    public string DiscountType { get; set; } = "FixedAmount"; // FixedAmount, Percentage
    public decimal DiscountValue { get; set; }
    public decimal? MaxDiscountAmount { get; set; }
    public decimal MinOrderAmount { get; set; }
    public int UsageLimit { get; set; } = 100;
    public int PerUserLimit { get; set; } = 1;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
}

public class UpdateStatusRequestDto
{
    public bool IsActive { get; set; }
}

public class FlashSaleItemDto
{
    public long FlashSaleItemId { get; set; }
    public long FlashSaleId { get; set; }
    public long VariantId { get; set; }
    public long ProductId { get; set; }
    public string ProductName { get; set; } = null!;
    public string VariantName { get; set; } = null!;
    public string SKU { get; set; } = null!;
    public string? ThumbnailUrl { get; set; }
    public decimal OriginalPrice { get; set; }
    public decimal SalePrice { get; set; }
    public int QuantityLimit { get; set; }
    public int SoldQuantity { get; set; }
    public int RemainingQuantity => Math.Max(0, QuantityLimit - SoldQuantity);
    public int MaxPerCustomer { get; set; }
}

public class FlashSaleDto
{
    public long FlashSaleId { get; set; }
    public string Title { get; set; } = null!;
    public string? Description { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public bool IsActive { get; set; }
    public string LiveStatus { get; set; } = null!; // Upcoming, Live, Ended
    public List<FlashSaleItemDto> Items { get; set; } = [];
}

public class CreateFlashSaleItemRequestDto
{
    public long VariantId { get; set; }
    public decimal SalePrice { get; set; }
    public int QuantityLimit { get; set; }
    public int MaxPerCustomer { get; set; } = 2;
}

public class CreateFlashSaleRequestDto
{
    public string Title { get; set; } = null!;
    public string? Description { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public List<CreateFlashSaleItemRequestDto> Items { get; set; } = [];
}

public class VoucherEvaluationResult
{
    public long? PlatformVoucherId { get; set; }
    public string? PlatformVoucherCode { get; set; }
    public decimal PlatformDiscountAmount { get; set; }
    public Dictionary<long, AppliedShopVoucher> ShopVouchersBySellerId { get; set; } = new();
    public decimal TotalShopDiscountAmount => ShopVouchersBySellerId.Values.Sum(v => v.DiscountAmount);
    public decimal TotalDiscountAmount => PlatformDiscountAmount + TotalShopDiscountAmount;
}

public sealed record AppliedShopVoucher(
    long VoucherId,
    string Code,
    long ShopId,
    decimal DiscountAmount);

public class ActiveFlashSaleDeal
{
    public long FlashSaleItemId { get; set; }
    public long FlashSaleId { get; set; }
    public long VariantId { get; set; }
    public decimal SalePrice { get; set; }
    public int QuantityLimit { get; set; }
    public int SoldQuantity { get; set; }
    public int MaxPerCustomer { get; set; }
}

public class CreateVoucherRequestValidator : AbstractValidator<CreateVoucherRequestDto>
{
    public CreateVoucherRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(40).Matches("^[A-Za-z0-9_-]+$")
            .WithMessage("Mã voucher chỉ gồm chữ cái, số, dấu gạch ngang hoặc gạch dưới.");
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.DiscountType).Must(t => t is "FixedAmount" or "Percentage")
            .WithMessage("Loại giảm giá phải là FixedAmount hoặc Percentage.");
        RuleFor(x => x.DiscountValue).GreaterThan(0);
        RuleFor(x => x.DiscountValue).LessThanOrEqualTo(100).When(x => x.DiscountType == "Percentage")
            .WithMessage("Giảm giá theo phần trăm không được vượt quá 100%.");
        RuleFor(x => x.MinOrderAmount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.UsageLimit).GreaterThan(0);
        RuleFor(x => x.PerUserLimit).GreaterThan(0);
        RuleFor(x => x.EndTime).GreaterThan(x => x.StartTime)
            .WithMessage("Thời gian kết thúc phải sau thời gian bắt đầu.");
    }
}

public class CreateFlashSaleRequestValidator : AbstractValidator<CreateFlashSaleRequestDto>
{
    public CreateFlashSaleRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(1000);
        RuleFor(x => x.EndTime).GreaterThan(x => x.StartTime)
            .WithMessage("Thời gian kết thúc Flash Sale phải sau thời gian bắt đầu.");
        RuleFor(x => x.Items).NotEmpty().WithMessage("Flash Sale phải có ít nhất 1 biến thể sản phẩm.");
        RuleForEach(x => x.Items).ChildRules(i =>
        {
            i.RuleFor(x => x.VariantId).GreaterThan(0);
            i.RuleFor(x => x.SalePrice).GreaterThanOrEqualTo(0);
            i.RuleFor(x => x.QuantityLimit).GreaterThan(0);
            i.RuleFor(x => x.MaxPerCustomer).GreaterThan(0);
        });
    }
}
