using FluentValidation;

namespace ECommerceWarehouse.Application.DTOs.Shipping;

public class ShippingRateDto
{
    public int ShippingRateId { get; set; }
    public string ZoneType { get; set; } = null!;
    public string ZoneName { get; set; } = null!;
    public decimal BaseFee { get; set; }
    public int BaseWeightGrams { get; set; }
    public decimal ExtraFeePerKg { get; set; }
    public decimal? FreeShipThreshold { get; set; }
    public int EstimatedDaysMin { get; set; }
    public int EstimatedDaysMax { get; set; }
    public bool IsActive { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class UpdateShippingRateRequestDto
{
    public string ZoneName { get; set; } = null!;
    public decimal BaseFee { get; set; }
    public int BaseWeightGrams { get; set; } = 1000;
    public decimal ExtraFeePerKg { get; set; }
    public decimal? FreeShipThreshold { get; set; }
    public int EstimatedDaysMin { get; set; } = 1;
    public int EstimatedDaysMax { get; set; } = 3;
    public bool IsActive { get; set; } = true;
}

public class ShippingQuoteDto
{
    public long SellerId { get; set; }
    public string SellerBusinessName { get; set; } = null!;
    public long WarehouseId { get; set; }
    public string WarehouseName { get; set; } = null!;
    public string? WarehouseProvince { get; set; }
    public string ZoneType { get; set; } = null!;
    public string ZoneName { get; set; } = null!;
    public double DistanceKm { get; set; }
    public int TotalWeightGrams { get; set; }
    public decimal Subtotal { get; set; }
    public decimal ShippingFee { get; set; }
    public bool IsFreeShip { get; set; }
    public int EstimatedDaysMin { get; set; }
    public int EstimatedDaysMax { get; set; }
}

public class CheckoutPreviewRequestDto
{
    public long AddressId { get; set; }
    public List<long>? CartItemIds { get; set; }
    public string? PlatformVoucherCode { get; set; }
    public Dictionary<long, string>? ShopVoucherCodes { get; set; }
}

public class CheckoutPreviewResponseDto
{
    public decimal Subtotal { get; set; }
    public decimal TotalShippingFee { get; set; }
    public decimal PlatformDiscountAmount { get; set; }
    public decimal ShopDiscountAmount { get; set; }
    public decimal TotalDiscountAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public List<ShippingQuoteDto> SellerQuotes { get; set; } = [];
}

public class UpdateShippingRateRequestValidator : AbstractValidator<UpdateShippingRateRequestDto>
{
    public UpdateShippingRateRequestValidator()
    {
        RuleFor(x => x.ZoneName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.BaseFee).GreaterThanOrEqualTo(0);
        RuleFor(x => x.BaseWeightGrams).GreaterThan(0);
        RuleFor(x => x.ExtraFeePerKg).GreaterThanOrEqualTo(0);
        RuleFor(x => x.FreeShipThreshold).GreaterThanOrEqualTo(0).When(x => x.FreeShipThreshold.HasValue);
        RuleFor(x => x.EstimatedDaysMin).GreaterThanOrEqualTo(1);
        RuleFor(x => x.EstimatedDaysMax).GreaterThanOrEqualTo(x => x.EstimatedDaysMin);
    }
}
