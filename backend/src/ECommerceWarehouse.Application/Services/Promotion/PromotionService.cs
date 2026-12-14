using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Promotion;
using ECommerceWarehouse.Domain.Entities.Promotion;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;

namespace ECommerceWarehouse.Application.Services;

public interface IPromotionService
{
    Task<List<VoucherDto>> GetAvailableVouchersAsync(long? shopId = null, string? scope = null, CancellationToken cancellationToken = default);
    Task<List<VoucherDto>> GetAdminVouchersAsync(string? scope = null, CancellationToken cancellationToken = default);
    Task<List<VoucherDto>> GetMySellerVouchersAsync(CancellationToken cancellationToken = default);
    Task<VoucherDto> CreatePlatformVoucherAsync(CreateVoucherRequestDto request, CancellationToken cancellationToken = default);
    Task<VoucherDto> CreateSellerVoucherAsync(CreateVoucherRequestDto request, CancellationToken cancellationToken = default);
    Task<VoucherDto> SetVoucherStatusAsync(long voucherId, bool isActive, bool sellerScoped, CancellationToken cancellationToken = default);

    Task<VoucherEvaluationResult> EvaluateCheckoutVouchersAsync(
        long customerId,
        string? platformVoucherCode,
        Dictionary<long, string>? shopVoucherCodesByShopId,
        IReadOnlyList<(long SellerId, long ShopId, decimal Subtotal)> sellerGroups,
        CancellationToken cancellationToken = default);

    Task ConsumeCheckoutVouchersAsync(
        long customerId,
        long orderId,
        Dictionary<long, long> sellerOrderIdBySellerId,
        VoucherEvaluationResult evaluation,
        CancellationToken cancellationToken = default);

    Task ReleasePromotionsForCancelledOrderAsync(
        long orderId,
        DateTime orderCreatedAtUtc,
        IReadOnlyCollection<long>? cancelledSellerOrderIds,
        bool allSellerOrdersCancelled,
        IReadOnlyList<(long VariantId, decimal UnitPrice, int Quantity)> cancelledItems,
        CancellationToken cancellationToken = default);

    Task<List<FlashSaleDto>> GetActiveFlashSalesAsync(CancellationToken cancellationToken = default);
    Task<List<FlashSaleDto>> GetAdminFlashSalesAsync(CancellationToken cancellationToken = default);
    Task<FlashSaleDto> CreateFlashSaleAsync(CreateFlashSaleRequestDto request, CancellationToken cancellationToken = default);
    Task<FlashSaleDto> SetFlashSaleStatusAsync(long flashSaleId, bool isActive, CancellationToken cancellationToken = default);

    Task<Dictionary<long, ActiveFlashSaleDeal>> GetActiveFlashSaleDealsAsync(
        IReadOnlyCollection<long> variantIds,
        CancellationToken cancellationToken = default);

    Task ConsumeFlashSaleItemAsync(long flashSaleItemId, int quantity, CancellationToken cancellationToken = default);
}

public class PromotionService : IPromotionService
{
    private readonly IPromotionRepository _repo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IApprovedSellerResolver _approvedSellerResolver;
    private readonly IValidator<CreateVoucherRequestDto> _voucherValidator;
    private readonly IValidator<CreateFlashSaleRequestDto> _flashSaleValidator;

    public PromotionService(
        IPromotionRepository repo,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IApprovedSellerResolver approvedSellerResolver,
        IValidator<CreateVoucherRequestDto> voucherValidator,
        IValidator<CreateFlashSaleRequestDto> flashSaleValidator)
    {
        _repo = repo;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _approvedSellerResolver = approvedSellerResolver;
        _voucherValidator = voucherValidator;
        _flashSaleValidator = flashSaleValidator;
    }

    public Task<List<VoucherDto>> GetAvailableVouchersAsync(long? shopId = null, string? scope = null, CancellationToken cancellationToken = default)
        => _repo.GetAvailableVouchersAsync(shopId, scope, DateTime.UtcNow, cancellationToken);

    public Task<List<VoucherDto>> GetAdminVouchersAsync(string? scope = null, CancellationToken cancellationToken = default)
        => _repo.GetAllVouchersAsync(scope, null, cancellationToken);

    public async Task<List<VoucherDto>> GetMySellerVouchersAsync(CancellationToken cancellationToken = default)
    {
        var seller = await _approvedSellerResolver.RequireApprovedSellerAsync(cancellationToken);
        return await _repo.GetSellerVouchersAsync(seller.SellerId, cancellationToken);
    }

    public async Task<VoucherDto> CreatePlatformVoucherAsync(CreateVoucherRequestDto request, CancellationToken cancellationToken = default)
    {
        await _voucherValidator.ValidateAndThrowAsync(request, cancellationToken);
        var userId = _currentUser.UserId ?? throw BusinessException.Unauthorized();
        var code = request.Code.Trim().ToUpperInvariant();

        if (await _repo.VoucherCodeExistsAsync(code, cancellationToken))
        {
            throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Mã voucher '{code}' đã tồn tại.", 409);
        }

        var entity = new Voucher
        {
            Code = code,
            Title = request.Title.Trim(),
            Scope = "Platform",
            ShopId = null,
            DiscountType = request.DiscountType,
            DiscountValue = request.DiscountValue,
            MaxDiscountAmount = request.MaxDiscountAmount,
            MinOrderAmount = request.MinOrderAmount,
            UsageLimit = request.UsageLimit,
            UsedCount = 0,
            PerUserLimit = request.PerUserLimit,
            StartTime = request.StartTime.ToUniversalTime(),
            EndTime = request.EndTime.ToUniversalTime(),
            IsActive = true,
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow
        };

        await _repo.AddVoucherAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return MapVoucher(entity, null);
    }

    public async Task<VoucherDto> CreateSellerVoucherAsync(CreateVoucherRequestDto request, CancellationToken cancellationToken = default)
    {
        await _voucherValidator.ValidateAndThrowAsync(request, cancellationToken);
        var userId = _currentUser.UserId ?? throw BusinessException.Unauthorized();
        var seller = await _approvedSellerResolver.RequireApprovedSellerAsync(cancellationToken);

        if (!request.ShopId.HasValue || request.ShopId.Value <= 0)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Voucher của Shop bắt buộc phải chọn gian hàng áp dụng.", 400);
        }

        if (!await _repo.ShopBelongsToSellerAsync(request.ShopId.Value, seller.SellerId, cancellationToken))
        {
            throw new BusinessException(ErrorCodes.Forbidden, "Gian hàng không thuộc quyền sở hữu của bạn.", 403);
        }

        var code = request.Code.Trim().ToUpperInvariant();
        if (await _repo.VoucherCodeExistsAsync(code, cancellationToken))
        {
            throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Mã voucher '{code}' đã tồn tại.", 409);
        }

        var entity = new Voucher
        {
            Code = code,
            Title = request.Title.Trim(),
            Scope = "Shop",
            ShopId = request.ShopId.Value,
            DiscountType = request.DiscountType,
            DiscountValue = request.DiscountValue,
            MaxDiscountAmount = request.MaxDiscountAmount,
            MinOrderAmount = request.MinOrderAmount,
            UsageLimit = request.UsageLimit,
            UsedCount = 0,
            PerUserLimit = request.PerUserLimit,
            StartTime = request.StartTime.ToUniversalTime(),
            EndTime = request.EndTime.ToUniversalTime(),
            IsActive = true,
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow
        };

        await _repo.AddVoucherAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return MapVoucher(entity, null);
    }

    public async Task<VoucherDto> SetVoucherStatusAsync(long voucherId, bool isActive, bool sellerScoped, CancellationToken cancellationToken = default)
    {
        var voucher = await _repo.GetVoucherByIdAsync(voucherId, cancellationToken)
            ?? throw new NotFoundException("Voucher", voucherId);

        if (sellerScoped)
        {
            var seller = await _approvedSellerResolver.RequireApprovedSellerAsync(cancellationToken);
            if (voucher.Scope != "Shop" || !voucher.ShopId.HasValue ||
                !await _repo.ShopBelongsToSellerAsync(voucher.ShopId.Value, seller.SellerId, cancellationToken))
            {
                throw new BusinessException(ErrorCodes.Forbidden, "Bạn không có quyền chỉnh sửa voucher này.", 403);
            }
        }

        voucher.IsActive = isActive;
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return MapVoucher(voucher, voucher.Shop?.ShopName);
    }

    public async Task<VoucherEvaluationResult> EvaluateCheckoutVouchersAsync(
        long customerId,
        string? platformVoucherCode,
        Dictionary<long, string>? shopVoucherCodesByShopId,
        IReadOnlyList<(long SellerId, long ShopId, decimal Subtotal)> sellerGroups,
        CancellationToken cancellationToken = default)
    {
        var result = new VoucherEvaluationResult();
        var utcNow = DateTime.UtcNow;

        // 1. Đánh giá mã giảm giá của từng Shop (chi phí do Shop chịu khi quyết toán)
        if (shopVoucherCodesByShopId is { Count: > 0 })
        {
            foreach (var group in sellerGroups)
            {
                if (!shopVoucherCodesByShopId.TryGetValue(group.ShopId, out var rawCode) || string.IsNullOrWhiteSpace(rawCode))
                {
                    continue;
                }

                var code = rawCode.Trim().ToUpperInvariant();
                var voucher = await _repo.GetVoucherByCodeAsync(code, cancellationToken)
                    ?? throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Mã giảm giá shop '{code}' không tồn tại.", 409);

                if (voucher.Scope != "Shop" || voucher.ShopId != group.ShopId)
                {
                    throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Mã '{code}' không áp dụng cho gian hàng này.", 409);
                }

                await ValidateVoucherEligibilityAsync(voucher, customerId, group.Subtotal, utcNow, cancellationToken);
                var discount = ComputeDiscount(voucher, group.Subtotal);
                result.ShopVouchersBySellerId[group.SellerId] = new AppliedShopVoucher(voucher.VoucherId, voucher.Code, group.ShopId, discount);
            }
        }

        // 2. Đánh giá tối đa 1 mã giảm giá toàn Sàn (chi phí do Sàn chịu, không trừ vào đối soát Seller)
        if (!string.IsNullOrWhiteSpace(platformVoucherCode))
        {
            var code = platformVoucherCode.Trim().ToUpperInvariant();
            var voucher = await _repo.GetVoucherByCodeAsync(code, cancellationToken)
                ?? throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Mã giảm giá sàn '{code}' không tồn tại.", 409);

            if (voucher.Scope != "Platform")
            {
                throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Mã '{code}' là mã của Shop, không phải mã toàn sàn.", 409);
            }

            var totalOrderSubtotal = sellerGroups.Sum(g => g.Subtotal);
            var remainingAfterShop = Math.Max(0m, totalOrderSubtotal - result.TotalShopDiscountAmount);
            await ValidateVoucherEligibilityAsync(voucher, customerId, totalOrderSubtotal, utcNow, cancellationToken);

            result.PlatformVoucherId = voucher.VoucherId;
            result.PlatformVoucherCode = voucher.Code;
            result.PlatformDiscountAmount = ComputeDiscount(voucher, remainingAfterShop);
        }

        return result;
    }

    public async Task ConsumeCheckoutVouchersAsync(
        long customerId,
        long orderId,
        Dictionary<long, long> sellerOrderIdBySellerId,
        VoucherEvaluationResult evaluation,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        foreach (var (sellerId, applied) in evaluation.ShopVouchersBySellerId)
        {
            var consumed = await _repo.TryConsumeVoucherAtomicAsync(applied.VoucherId, cancellationToken);
            if (!consumed)
            {
                throw new BusinessException(ErrorCodes.ConcurrencyConflict, $"Mã giảm giá '{applied.Code}' vừa hết lượt sử dụng.", 409);
            }

            await _repo.AddVoucherUsageAsync(new VoucherUsage
            {
                VoucherId = applied.VoucherId,
                OrderId = orderId,
                SellerOrderId = sellerOrderIdBySellerId.TryGetValue(sellerId, out var soId) ? soId : null,
                CustomerId = customerId,
                DiscountAmount = applied.DiscountAmount,
                UsedAt = now
            }, cancellationToken);
        }

        if (evaluation.PlatformVoucherId.HasValue && evaluation.PlatformDiscountAmount > 0)
        {
            var consumed = await _repo.TryConsumeVoucherAtomicAsync(evaluation.PlatformVoucherId.Value, cancellationToken);
            if (!consumed)
            {
                throw new BusinessException(ErrorCodes.ConcurrencyConflict, $"Mã giảm giá sàn '{evaluation.PlatformVoucherCode}' vừa hết lượt sử dụng.", 409);
            }

            await _repo.AddVoucherUsageAsync(new VoucherUsage
            {
                VoucherId = evaluation.PlatformVoucherId.Value,
                OrderId = orderId,
                SellerOrderId = null,
                CustomerId = customerId,
                DiscountAmount = evaluation.PlatformDiscountAmount,
                UsedAt = now
            }, cancellationToken);
        }
    }

    public async Task ReleasePromotionsForCancelledOrderAsync(
        long orderId,
        DateTime orderCreatedAtUtc,
        IReadOnlyCollection<long>? cancelledSellerOrderIds,
        bool allSellerOrdersCancelled,
        IReadOnlyList<(long VariantId, decimal UnitPrice, int Quantity)> cancelledItems,
        CancellationToken cancellationToken = default)
    {
        var usages = await _repo.GetVoucherUsagesByOrderIdAsync(orderId, cancellationToken);
        if (usages.Count > 0)
        {
            var cancelledSet = cancelledSellerOrderIds is { Count: > 0 }
                ? new HashSet<long>(cancelledSellerOrderIds)
                : null;

            var toRelease = allSellerOrdersCancelled
                ? usages
                : usages.Where(u =>
                    u.SellerOrderId.HasValue &&
                    cancelledSet != null &&
                    cancelledSet.Contains(u.SellerOrderId.Value)).ToList();

            foreach (var usage in toRelease)
            {
                await _repo.ReleaseVoucherAtomicAsync(usage.VoucherId, cancellationToken);
            }

            if (toRelease.Count > 0)
            {
                _repo.RemoveVoucherUsages(toRelease);
            }
        }

        if (cancelledItems.Count > 0)
        {
            await _repo.ReleaseFlashSaleItemsForOrderItemsAsync(orderCreatedAtUtc, cancelledItems, cancellationToken);
        }
    }

    public Task<List<FlashSaleDto>> GetActiveFlashSalesAsync(CancellationToken cancellationToken = default)
        => _repo.GetPublicFlashSalesAsync(DateTime.UtcNow, cancellationToken);

    public Task<List<FlashSaleDto>> GetAdminFlashSalesAsync(CancellationToken cancellationToken = default)
        => _repo.GetAllFlashSalesAsync(DateTime.UtcNow, cancellationToken);

    public async Task<FlashSaleDto> CreateFlashSaleAsync(CreateFlashSaleRequestDto request, CancellationToken cancellationToken = default)
    {
        await _flashSaleValidator.ValidateAndThrowAsync(request, cancellationToken);
        var userId = _currentUser.UserId ?? throw BusinessException.Unauthorized();

        var distinctVariants = request.Items.GroupBy(i => i.VariantId).Select(g => g.First()).ToList();
        var entity = new FlashSale
        {
            Title = request.Title.Trim(),
            Description = request.Description?.Trim(),
            StartTime = request.StartTime.ToUniversalTime(),
            EndTime = request.EndTime.ToUniversalTime(),
            IsActive = true,
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            Items = distinctVariants.Select(i => new FlashSaleItem
            {
                VariantId = i.VariantId,
                SalePrice = i.SalePrice,
                QuantityLimit = i.QuantityLimit,
                SoldQuantity = 0,
                MaxPerCustomer = i.MaxPerCustomer
            }).ToList()
        };

        await _repo.AddFlashSaleAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var all = await _repo.GetAllFlashSalesAsync(DateTime.UtcNow, cancellationToken);
        return all.First(f => f.FlashSaleId == entity.FlashSaleId);
    }

    public async Task<FlashSaleDto> SetFlashSaleStatusAsync(long flashSaleId, bool isActive, CancellationToken cancellationToken = default)
    {
        var fs = await _repo.GetFlashSaleByIdAsync(flashSaleId, cancellationToken)
            ?? throw new NotFoundException("FlashSale", flashSaleId);
        fs.IsActive = isActive;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var all = await _repo.GetAllFlashSalesAsync(DateTime.UtcNow, cancellationToken);
        return all.First(f => f.FlashSaleId == fs.FlashSaleId);
    }

    public Task<Dictionary<long, ActiveFlashSaleDeal>> GetActiveFlashSaleDealsAsync(
        IReadOnlyCollection<long> variantIds,
        CancellationToken cancellationToken = default)
        => _repo.GetActiveFlashSaleDealsAsync(variantIds, DateTime.UtcNow, cancellationToken);

    public async Task ConsumeFlashSaleItemAsync(long flashSaleItemId, int quantity, CancellationToken cancellationToken = default)
    {
        var ok = await _repo.TryConsumeFlashSaleItemAtomicAsync(flashSaleItemId, quantity, cancellationToken);
        if (!ok)
        {
            throw new BusinessException(
                ErrorCodes.ConcurrencyConflict,
                "Suất mua Flash Sale cho sản phẩm này vừa hết. Vui lòng kiểm tra lại giỏ hàng.",
                409);
        }
    }

    private async Task ValidateVoucherEligibilityAsync(
        Voucher voucher,
        long customerId,
        decimal eligibleAmount,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        if (!voucher.IsActive)
        {
            throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Mã '{voucher.Code}' hiện đã tạm ngưng.", 409);
        }
        if (utcNow < voucher.StartTime || utcNow > voucher.EndTime)
        {
            throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Mã '{voucher.Code}' chưa tới hạn hoặc đã hết hạn áp dụng.", 409);
        }
        if (voucher.UsedCount >= voucher.UsageLimit)
        {
            throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Mã '{voucher.Code}' đã hết lượt sử dụng.", 409);
        }
        if (eligibleAmount < voucher.MinOrderAmount)
        {
            throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Đơn hàng chưa đạt mức tối thiểu {voucher.MinOrderAmount:N0}đ để dùng mã '{voucher.Code}'.", 409);
        }

        var userUsed = await _repo.CountCustomerVoucherUsagesAsync(voucher.VoucherId, customerId, cancellationToken);
        if (userUsed >= voucher.PerUserLimit)
        {
            throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Bạn đã sử dụng hết lượt cho phép của mã '{voucher.Code}'.", 409);
        }
    }

    private static decimal ComputeDiscount(Voucher voucher, decimal baseAmount)
    {
        if (baseAmount <= 0) return 0m;
        decimal discount;
        if (string.Equals(voucher.DiscountType, "Percentage", StringComparison.OrdinalIgnoreCase))
        {
            discount = Math.Round(baseAmount * (voucher.DiscountValue / 100m), 0, MidpointRounding.AwayFromZero);
            if (voucher.MaxDiscountAmount.HasValue && discount > voucher.MaxDiscountAmount.Value)
            {
                discount = voucher.MaxDiscountAmount.Value;
            }
        }
        else
        {
            discount = voucher.DiscountValue;
        }
        return Math.Min(baseAmount, Math.Max(0m, discount));
    }

    private static VoucherDto MapVoucher(Voucher v, string? shopName) => new()
    {
        VoucherId = v.VoucherId,
        Code = v.Code,
        Title = v.Title,
        Scope = v.Scope,
        ShopId = v.ShopId,
        ShopName = shopName,
        DiscountType = v.DiscountType,
        DiscountValue = v.DiscountValue,
        MaxDiscountAmount = v.MaxDiscountAmount,
        MinOrderAmount = v.MinOrderAmount,
        UsageLimit = v.UsageLimit,
        UsedCount = v.UsedCount,
        PerUserLimit = v.PerUserLimit,
        StartTime = v.StartTime,
        EndTime = v.EndTime,
        IsActive = v.IsActive,
        CreatedAt = v.CreatedAt
    };
}
