using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Shipping;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;

namespace ECommerceWarehouse.Application.Services;

public interface IShippingRateService
{
    Task<List<ShippingRateDto>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<ShippingRateDto> UpdateAsync(int id, UpdateShippingRateRequestDto request, CancellationToken cancellationToken = default);
    Task<ShippingQuoteDto> CalculateQuoteAsync(
        long sellerId,
        string sellerBusinessName,
        long warehouseId,
        string warehouseName,
        string? warehouseProvince,
        string? warehouseAddress,
        decimal? warehouseLat,
        decimal? warehouseLng,
        string destinationProvince,
        int totalWeightGrams,
        decimal subtotal,
        CancellationToken cancellationToken = default);
}

public class ShippingRateService : IShippingRateService
{
    private static readonly Dictionary<string, ShippingRate> DefaultRates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["IntraProvince"] = new() { ZoneType = "IntraProvince", ZoneName = "Nội tỉnh / Nội thành", BaseFee = 15000m, BaseWeightGrams = 1000, ExtraFeePerKg = 4000m, FreeShipThreshold = 500000m, EstimatedDaysMin = 1, EstimatedDaysMax = 2, IsActive = true },
        ["IntraRegion"] = new() { ZoneType = "IntraRegion", ZoneName = "Nội miền (cùng vùng)", BaseFee = 25000m, BaseWeightGrams = 1000, ExtraFeePerKg = 6000m, FreeShipThreshold = 800000m, EstimatedDaysMin = 2, EstimatedDaysMax = 3, IsActive = true },
        ["InterRegion"] = new() { ZoneType = "InterRegion", ZoneName = "Liên miền (Bắc-Trung-Nam)", BaseFee = 35000m, BaseWeightGrams = 1000, ExtraFeePerKg = 8000m, FreeShipThreshold = 1200000m, EstimatedDaysMin = 3, EstimatedDaysMax = 5, IsActive = true },
    };

    private readonly IShippingRateRepository _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IValidator<UpdateShippingRateRequestDto> _validator;

    public ShippingRateService(
        IShippingRateRepository repository,
        IUnitOfWork unitOfWork,
        IValidator<UpdateShippingRateRequestDto> validator)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
        _validator = validator;
    }

    public async Task<List<ShippingRateDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var rates = await _repository.GetAllAsync(cancellationToken);
        return rates.Select(MapToDto).ToList();
    }

    public async Task<ShippingRateDto> UpdateAsync(
        int id,
        UpdateShippingRateRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _validator.ValidateAndThrowAsync(request, cancellationToken);
        var rate = await _repository.GetByIdForUpdateAsync(id, cancellationToken)
            ?? throw new NotFoundException("ShippingRate", id);

        rate.ZoneName = request.ZoneName.Trim();
        rate.BaseFee = request.BaseFee;
        rate.BaseWeightGrams = request.BaseWeightGrams;
        rate.ExtraFeePerKg = request.ExtraFeePerKg;
        rate.FreeShipThreshold = request.FreeShipThreshold;
        rate.EstimatedDaysMin = request.EstimatedDaysMin;
        rate.EstimatedDaysMax = request.EstimatedDaysMax;
        rate.IsActive = request.IsActive;
        rate.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return MapToDto(rate);
    }

    public async Task<ShippingQuoteDto> CalculateQuoteAsync(
        long sellerId,
        string sellerBusinessName,
        long warehouseId,
        string warehouseName,
        string? warehouseProvince,
        string? warehouseAddress,
        decimal? warehouseLat,
        decimal? warehouseLng,
        string destinationProvince,
        int totalWeightGrams,
        decimal subtotal,
        CancellationToken cancellationToken = default)
    {
        var zoneType = VietnamGeoHelper.ResolveZoneType(warehouseProvince, warehouseAddress, destinationProvince);
        var distanceKm = VietnamGeoHelper.EstimateDistanceKm(warehouseLat, warehouseLng, warehouseProvince, warehouseAddress, destinationProvince);

        var dbRates = await _repository.GetAllAsync(cancellationToken);
        var rate = dbRates.FirstOrDefault(r => r.IsActive && string.Equals(r.ZoneType, zoneType, StringComparison.OrdinalIgnoreCase))
            ?? DefaultRates[zoneType];

        var effectiveWeight = Math.Max(100, totalWeightGrams);
        var isFreeShip = rate.FreeShipThreshold.HasValue && subtotal >= rate.FreeShipThreshold.Value;

        decimal fee = 0m;
        if (!isFreeShip)
        {
            fee = rate.BaseFee;
            var extraGrams = effectiveWeight - rate.BaseWeightGrams;
            if (extraGrams > 0)
            {
                var extraKg = (int)Math.Ceiling(extraGrams / 1000.0);
                fee += extraKg * rate.ExtraFeePerKg;
            }
        }

        var resolvedWhProvince = warehouseProvince ?? VietnamGeoHelper.ResolveProvince(warehouseAddress)?.CanonicalName;

        return new ShippingQuoteDto
        {
            SellerId = sellerId,
            SellerBusinessName = sellerBusinessName,
            WarehouseId = warehouseId,
            WarehouseName = warehouseName,
            WarehouseProvince = resolvedWhProvince,
            ZoneType = zoneType,
            ZoneName = rate.ZoneName,
            DistanceKm = distanceKm,
            TotalWeightGrams = effectiveWeight,
            Subtotal = subtotal,
            ShippingFee = fee,
            IsFreeShip = isFreeShip,
            EstimatedDaysMin = rate.EstimatedDaysMin,
            EstimatedDaysMax = rate.EstimatedDaysMax
        };
    }

    private static ShippingRateDto MapToDto(ShippingRate r) => new()
    {
        ShippingRateId = r.ShippingRateId,
        ZoneType = r.ZoneType,
        ZoneName = r.ZoneName,
        BaseFee = r.BaseFee,
        BaseWeightGrams = r.BaseWeightGrams,
        ExtraFeePerKg = r.ExtraFeePerKg,
        FreeShipThreshold = r.FreeShipThreshold,
        EstimatedDaysMin = r.EstimatedDaysMin,
        EstimatedDaysMax = r.EstimatedDaysMax,
        IsActive = r.IsActive,
        UpdatedAt = r.UpdatedAt
    };
}
