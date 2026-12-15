using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Application.DTOs.Promotion;
using ECommerceWarehouse.Application.DTOs.Shipping;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.Application.Services;

public class OrderService : IOrderService
{
    private readonly IOrderRepository _orderRepository;
    private readonly IRefundRepository _refundRepository;
    private readonly IInventoryIssueRepository _issueRepository;
    private readonly IInventoryLedgerService _inventoryLedgerService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IValidator<CheckoutRequestDto> _checkoutValidator;
    private readonly IValidator<CancelOrderRequestDto> _cancelValidator;
    private readonly IValidator<OrderQueryDto> _queryValidator;
    private readonly IValidator<CreatePaymentRequestDto> _paymentValidator;
    private readonly IShippingRateService? _shippingRateService;
    private readonly IPromotionService? _promotionService;
    private readonly IRecommendationCacheInvalidator? _cacheInvalidator;
    private readonly ITrackingPositionService _trackingPositionService;
    private readonly ITrackingEventWriter _trackingEventWriter;
    private readonly IConfiguration? _configuration;
    private readonly INotificationService? _notificationService;

    public OrderService(
        IOrderRepository orderRepository,
        IRefundRepository refundRepository,
        IInventoryIssueRepository issueRepository,
        IInventoryLedgerService inventoryLedgerService,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IValidator<CheckoutRequestDto> checkoutValidator,
        IValidator<CancelOrderRequestDto> cancelValidator,
        IValidator<OrderQueryDto> queryValidator,
        IValidator<CreatePaymentRequestDto> paymentValidator,
        IShippingRateService? shippingRateService = null,
        IPromotionService? promotionService = null,
        IRecommendationCacheInvalidator? cacheInvalidator = null,
        ITrackingPositionService? trackingPositionService = null,
        ITrackingEventWriter? trackingEventWriter = null,
        IConfiguration? configuration = null,
        INotificationService? notificationService = null)
    {
        _orderRepository = orderRepository;
        _refundRepository = refundRepository;
        _issueRepository = issueRepository;
        _inventoryLedgerService = inventoryLedgerService;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _checkoutValidator = checkoutValidator;
        _cancelValidator = cancelValidator;
        _queryValidator = queryValidator;
        _paymentValidator = paymentValidator;
        _shippingRateService = shippingRateService;
        _promotionService = promotionService;
        _cacheInvalidator = cacheInvalidator;
        _trackingPositionService = trackingPositionService ?? new TrackingPositionService(configuration);
        _trackingEventWriter = trackingEventWriter ?? new TrackingEventWriter(orderRepository);
        _configuration = configuration;
        _notificationService = notificationService;
    }

    public async Task<CheckoutPreviewResponseDto> PreviewCheckoutAsync(
        CheckoutPreviewRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var customerId = RequireCurrentUserId();
        var address = await _orderRepository.GetCustomerAddressAsync(customerId, request.AddressId, cancellationToken)
            ?? throw new NotFoundException("UserAddress", request.AddressId);

        var cartItems = await LoadAndValidateCartItemsAsync(customerId, request.CartItemIds, cancellationToken);
        var flashDeals = _promotionService != null
            ? await _promotionService.GetActiveFlashSaleDealsAsync(
                cartItems.Select(c => c.VariantId).Distinct().ToList(),
                cancellationToken)
            : new Dictionary<long, ActiveFlashSaleDeal>();

        var planned = await PlanWarehouseAllocationsAsync(cartItems, address.Province, flashDeals, cancellationToken);

        var subtotal = planned.Sum(p => p.SellerSubtotal);
        var quotes = new List<ShippingQuoteDto>(planned.Count);
        decimal totalShippingFee = 0m;

        foreach (var group in planned)
        {
            var totalWeightGrams = group.Lines.Sum(l => (l.CartItem.Variant.WeightGrams ?? 500) * l.CartItem.Quantity);
            var quote = _shippingRateService != null
                ? await _shippingRateService.CalculateQuoteAsync(
                    group.SellerId,
                    group.SellerBusinessName,
                    group.WarehouseId,
                    group.WarehouseName,
                    group.WarehouseProvince,
                    group.WarehouseAddress,
                    group.WarehouseLat,
                    group.WarehouseLng,
                    address.Province,
                    totalWeightGrams,
                    group.SellerSubtotal,
                    cancellationToken)
                : new ShippingQuoteDto
                {
                    SellerId = group.SellerId,
                    SellerBusinessName = group.SellerBusinessName,
                    WarehouseId = group.WarehouseId,
                    WarehouseName = group.WarehouseName,
                    WarehouseProvince = group.WarehouseProvince,
                    ZoneType = VietnamGeoHelper.ResolveZoneType(group.WarehouseProvince, group.WarehouseAddress, address.Province),
                    ZoneName = "Tiêu chuẩn",
                    DistanceKm = group.DistanceKm,
                    TotalWeightGrams = Math.Max(100, totalWeightGrams),
                    Subtotal = group.SellerSubtotal,
                    ShippingFee = 0m,
                    IsFreeShip = true,
                    EstimatedDaysMin = 1,
                    EstimatedDaysMax = 3
                };

            quotes.Add(quote);
            totalShippingFee += quote.ShippingFee;
        }

        var voucherEval = _promotionService != null
            ? await _promotionService.EvaluateCheckoutVouchersAsync(
                customerId,
                request.PlatformVoucherCode,
                request.ShopVoucherCodes,
                planned.Select(p => (p.SellerId, p.ShopId, p.SellerSubtotal)).ToList(),
                cancellationToken)
            : new VoucherEvaluationResult();

        var totalDiscount = Math.Min(subtotal + totalShippingFee, voucherEval.TotalDiscountAmount);

        return new CheckoutPreviewResponseDto
        {
            Subtotal = subtotal,
            TotalShippingFee = totalShippingFee,
            PlatformDiscountAmount = voucherEval.PlatformDiscountAmount,
            ShopDiscountAmount = voucherEval.TotalShopDiscountAmount,
            TotalDiscountAmount = totalDiscount,
            TotalAmount = subtotal + totalShippingFee - totalDiscount,
            SellerQuotes = quotes
        };
    }

    private sealed record PlannedSellerAllocation(
        long SellerId,
        long ShopId,
        string SellerBusinessName,
        long WarehouseId,
        string WarehouseName,
        string? WarehouseProvince,
        string? WarehouseAddress,
        decimal? WarehouseLat,
        decimal? WarehouseLng,
        double DistanceKm,
        decimal SellerSubtotal,
        List<(Domain.Entities.Customer.CartItem CartItem, decimal EffectiveUnitPrice, ActiveFlashSaleDeal? FlashDeal, List<(Inventory Inv, int Qty)> Bins)> Lines);

    private async Task<List<Domain.Entities.Customer.CartItem>> LoadAndValidateCartItemsAsync(
        long customerId,
        List<long>? cartItemIds,
        CancellationToken cancellationToken)
    {
        var cartItems = await _orderRepository.GetCartItemsForCheckoutAsync(customerId, cartItemIds, cancellationToken);
        if (cartItems.Count == 0)
        {
            throw new BusinessException(
                ErrorCodes.BusinessRuleViolation,
                "Giỏ hàng trống hoặc không tìm thấy sản phẩm được chọn để đặt hàng.",
                409);
        }

        if (cartItemIds is { Count: > 0 })
        {
            var foundIds = cartItems.Select(ci => ci.CartItemId).ToHashSet();
            var missingCartItemId = cartItemIds.Distinct().FirstOrDefault(id => !foundIds.Contains(id));
            if (missingCartItemId != 0)
            {
                throw new NotFoundException("CartItem", missingCartItemId);
            }
        }

        foreach (var item in cartItems)
        {
            var variant = item.Variant;
            var product = variant.Product;
            var shop = product.Shop;
            var seller = shop.Seller;

            if (!variant.IsActive ||
                product.ProductStatus != Domain.Enums.ProductStatus.Active ||
                (product.Category != null && !product.Category.IsActive) ||
                !shop.IsActive ||
                seller.Status != SellerStatus.Approved)
            {
                throw new BusinessException(
                    ErrorCodes.ProductNotAvailable,
                    $"Sản phẩm '{product.ProductName} - {variant.VariantName}' hiện không còn bán.",
                    409);
            }
        }

        return cartItems;
    }

    private async Task<List<PlannedSellerAllocation>> PlanWarehouseAllocationsAsync(
        List<Domain.Entities.Customer.CartItem> cartItems,
        string destinationProvince,
        Dictionary<long, ActiveFlashSaleDeal> flashDeals,
        CancellationToken cancellationToken)
    {
        var sellerGroups = cartItems
            .GroupBy(ci => ci.Variant.Product.Shop.SellerId)
            .ToList();

        var plannedAllocations = new List<PlannedSellerAllocation>();

        foreach (var group in sellerGroups)
        {
            var firstShop = group.First().Variant.Product.Shop;
            var firstSeller = firstShop.Seller;
            var itemInventories = new Dictionary<long, List<Inventory>>();
            foreach (var cartItem in group)
            {
                var bins = await _orderRepository.GetSellablePlatformInventoriesAsync(cartItem.VariantId, cancellationToken);
                itemInventories[cartItem.CartItemId] = bins;
            }

            var candidateWarehouseIds = itemInventories.Values
                .SelectMany(list => list.Select(i => i.WarehouseId))
                .Distinct()
                .ToList();

            var feasibleCandidates = new List<(
                long WarehouseId,
                Warehouse? Warehouse,
                double DistanceKm,
                int TotalAvailableInWh,
                List<(Domain.Entities.Customer.CartItem CartItem, decimal EffectiveUnitPrice, ActiveFlashSaleDeal? FlashDeal, List<(Inventory Inv, int Qty)> Bins)> Lines)>();

            foreach (var whId in candidateWarehouseIds)
            {
                var tempLines = new List<(Domain.Entities.Customer.CartItem, decimal, ActiveFlashSaleDeal?, List<(Inventory, int)>)>();
                var allSatisfied = true;
                Warehouse? whEntity = null;
                int totalAvail = 0;

                foreach (var cartItem in group)
                {
                    var binsInWh = itemInventories[cartItem.CartItemId]
                        .Where(i => i.WarehouseId == whId)
                        .OrderByDescending(i => i.QuantityOnHand - i.QuantityReserved)
                        .ToList();

                    whEntity ??= binsInWh.Select(b => b.Location?.Warehouse).FirstOrDefault(w => w != null);
                    totalAvail += binsInWh.Sum(b => Math.Max(0, b.QuantityOnHand - b.QuantityReserved));

                    var remaining = cartItem.Quantity;
                    var picked = new List<(Inventory, int)>();

                    foreach (var bin in binsInWh)
                    {
                        if (remaining <= 0) break;
                        var avail = bin.QuantityOnHand - bin.QuantityReserved;
                        if (avail <= 0) continue;

                        var take = Math.Min(remaining, avail);
                        picked.Add((bin, take));
                        remaining -= take;
                    }

                    if (remaining > 0)
                    {
                        allSatisfied = false;
                        break;
                    }

                    ActiveFlashSaleDeal? appliedDeal = null;
                    var effectivePrice = cartItem.Variant.Price;
                    if (flashDeals.TryGetValue(cartItem.VariantId, out var deal) &&
                        cartItem.Quantity <= deal.MaxPerCustomer &&
                        deal.SoldQuantity + cartItem.Quantity <= deal.QuantityLimit &&
                        deal.SalePrice < effectivePrice)
                    {
                        appliedDeal = deal;
                        effectivePrice = deal.SalePrice;
                    }

                    tempLines.Add((cartItem, effectivePrice, appliedDeal, picked));
                }

                if (allSatisfied)
                {
                    var distKm = VietnamGeoHelper.EstimateDistanceKm(
                        whEntity?.Latitude,
                        whEntity?.Longitude,
                        whEntity?.Province,
                        whEntity?.Address,
                        destinationProvince);
                    feasibleCandidates.Add((whId, whEntity, distKm, totalAvail, tempLines));
                }
            }

            if (feasibleCandidates.Count == 0)
            {
                throw new BusinessException(
                    ErrorCodes.InsufficientStock,
                    "Một hoặc nhiều sản phẩm trong đơn không đủ tồn kho khả dụng tại kho sàn.",
                    409);
            }

            var best = feasibleCandidates
                .OrderBy(c => c.DistanceKm)
                .ThenByDescending(c => c.TotalAvailableInWh)
                .ThenBy(c => c.WarehouseId)
                .First();

            var sellerSubtotal = best.Lines.Sum(l => l.EffectiveUnitPrice * l.CartItem.Quantity);
            plannedAllocations.Add(new PlannedSellerAllocation(
                SellerId: group.Key,
                ShopId: firstShop.ShopId,
                SellerBusinessName: firstSeller.BusinessName,
                WarehouseId: best.WarehouseId,
                WarehouseName: best.Warehouse?.WarehouseName ?? $"Kho #{best.WarehouseId}",
                WarehouseProvince: best.Warehouse?.Province,
                WarehouseAddress: best.Warehouse?.Address,
                WarehouseLat: best.Warehouse?.Latitude,
                WarehouseLng: best.Warehouse?.Longitude,
                DistanceKm: best.DistanceKm,
                SellerSubtotal: sellerSubtotal,
                Lines: best.Lines));
        }

        return plannedAllocations;
    }

    public async Task<OrderDetailDto> CheckoutAsync(
        string idempotencyKey,
        CheckoutRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new BusinessException(
                ErrorCodes.ValidationError,
                "Header 'Idempotency-Key' là bắt buộc khi đặt hàng.",
                400);
        }

        var normalizedKey = idempotencyKey.Trim();
        if (normalizedKey.Length > 100)
        {
            throw new BusinessException(
                ErrorCodes.ValidationError,
                "Idempotency-Key không được vượt quá 100 ký tự.",
                400);
        }

        await _checkoutValidator.ValidateAndThrowAsync(request, cancellationToken);
        var customerId = RequireCurrentUserId();

        // 1. Idempotency check: trả lại đơn đã tạo trước đó nếu trùng Idempotency-Key
        var existingOrder = await _orderRepository.GetByIdempotencyKeyAsync(customerId, normalizedKey, cancellationToken);
        if (existingOrder != null)
        {
            return await _orderRepository.GetOrderDetailForCustomerAsync(customerId, existingOrder.OrderId, cancellationToken)
                ?? throw new NotFoundException("Order", existingOrder.OrderId);
        }

        // 2. Kiểm tra địa chỉ giao hàng thuộc chính Customer
        var address = await _orderRepository.GetCustomerAddressAsync(customerId, request.AddressId, cancellationToken)
            ?? throw new NotFoundException("UserAddress", request.AddressId);

        // 3. Đọc dòng giỏ hàng và kiểm tra sản phẩm/shop/seller từ DB
        var cartItems = await LoadAndValidateCartItemsAsync(customerId, request.CartItemIds, cancellationToken);

        var flashDeals = _promotionService != null
            ? await _promotionService.GetActiveFlashSaleDealsAsync(
                cartItems.Select(c => c.VariantId).Distinct().ToList(),
                cancellationToken)
            : new Dictionary<long, ActiveFlashSaleDeal>();

        // 4. Phân bổ kho sàn (Platform) thông minh gần địa chỉ khách nhất cho từng SellerOrder
        var plannedAllocations = await PlanWarehouseAllocationsAsync(cartItems, address.Province, flashDeals, cancellationToken);

        // 5. Tính phí vận chuyển thực tế theo tuyến & khối lượng + đánh giá Voucher (tối đa 1 mã Sàn + 1 mã/Shop)
        var isCod = request.PaymentMethod == PaymentMethods.COD;
        var now = DateTime.UtcNow;
        var orderSubtotal = plannedAllocations.Sum(g => g.SellerSubtotal);
        decimal shippingFee = 0m;
        if (_shippingRateService != null)
        {
            foreach (var group in plannedAllocations)
            {
                var totalWeightGrams = group.Lines.Sum(l => (l.CartItem.Variant.WeightGrams ?? 500) * l.CartItem.Quantity);
                var quote = await _shippingRateService.CalculateQuoteAsync(
                    group.SellerId,
                    group.SellerBusinessName,
                    group.WarehouseId,
                    group.WarehouseName,
                    group.WarehouseProvince,
                    group.WarehouseAddress,
                    group.WarehouseLat,
                    group.WarehouseLng,
                    address.Province,
                    totalWeightGrams,
                    group.SellerSubtotal,
                    cancellationToken);
                shippingFee += quote.ShippingFee;
            }
        }

        var voucherEval = _promotionService != null
            ? await _promotionService.EvaluateCheckoutVouchersAsync(
                customerId,
                request.PlatformVoucherCode,
                request.ShopVoucherCodes,
                plannedAllocations.Select(p => (p.SellerId, p.ShopId, p.SellerSubtotal)).ToList(),
                cancellationToken)
            : new VoucherEvaluationResult();

        var discountAmount = Math.Min(orderSubtotal + shippingFee, voucherEval.TotalDiscountAmount);
        long createdOrderId = 0;

        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var order = new Order
                {
                    CustomerId = customerId,
                    OrderCode = GenerateOrderCode(),
                    IdempotencyKey = normalizedKey,
                    RecipientName = address.RecipientName,
                    RecipientPhone = address.PhoneNumber,
                    ShippingProvince = address.Province,
                    ShippingDistrict = address.District,
                    ShippingWard = address.Ward,
                    ShippingStreetAddress = address.StreetAddress,
                    ShippingLatitude = address.Latitude,
                    ShippingLongitude = address.Longitude,
                    Subtotal = orderSubtotal,
                    ShippingFee = shippingFee,
                    DiscountAmount = discountAmount,
                    TotalAmount = orderSubtotal + shippingFee - discountAmount,
                    OrderStatus = isCod ? OrderStatuses.Confirmed : OrderStatuses.PendingPayment,
                    ExpiresAt = isCod ? null : now.AddMinutes(15),
                    Note = request.Note?.Trim(),
                    CreatedAt = now
                };

                var itemToBinsMap = new List<(OrderItem Item, ActiveFlashSaleDeal? FlashDeal, List<(Inventory Inv, int Qty)> Bins)>();
                var sellerOrderBySellerId = new Dictionary<long, SellerOrder>();

                foreach (var group in plannedAllocations)
                {
                    var shopDiscount = voucherEval.ShopVouchersBySellerId.TryGetValue(group.SellerId, out var sv)
                        ? sv.DiscountAmount
                        : 0m;

                    var sellerOrder = new SellerOrder
                    {
                        SellerId = group.SellerId,
                        WarehouseId = group.WarehouseId,
                        Subtotal = group.SellerSubtotal,
                        ShopDiscountAmount = shopDiscount,
                        Status = SellerOrderStatuses.Pending,
                        CreatedAt = now
                    };

                    foreach (var (cartItem, effectivePrice, flashDeal, bins) in group.Lines)
                    {
                        var orderItem = new OrderItem
                        {
                            VariantId = cartItem.VariantId,
                            ProductNameSnapshot = cartItem.Variant.Product.ProductName,
                            SKUSnapshot = cartItem.Variant.SKU,
                            UnitPrice = effectivePrice,
                            Quantity = cartItem.Quantity
                        };
                        sellerOrder.Items.Add(orderItem);
                        itemToBinsMap.Add((orderItem, flashDeal, bins));
                    }

                    order.SellerOrders.Add(sellerOrder);
                    sellerOrderBySellerId[group.SellerId] = sellerOrder;
                }

                await _orderRepository.AddOrderAsync(order, ct);
                await _unitOfWork.SaveChangesAsync(ct);

                // Khấu trừ nguyên tử Flash Sale & Voucher trong cùng Transaction
                if (_promotionService != null)
                {
                    foreach (var (orderItem, flashDeal, _) in itemToBinsMap)
                    {
                        if (flashDeal != null)
                        {
                            await _promotionService.ConsumeFlashSaleItemAsync(flashDeal.FlashSaleItemId, orderItem.Quantity, ct);
                        }
                    }

                    var sellerOrderIds = sellerOrderBySellerId.ToDictionary(k => k.Key, v => v.Value.SellerOrderId);
                    await _promotionService.ConsumeCheckoutVouchersAsync(customerId, order.OrderId, sellerOrderIds, voucherEval, ct);
                }

                // Giữ chỗ nguyên tử & ghi StockMovements cho từng OrderItem
                foreach (var (orderItem, _, bins) in itemToBinsMap)
                {
                    foreach (var (bin, qty) in bins)
                    {
                        await _inventoryLedgerService.ReserveStockAtomicAsync(
                            bin.InventoryId,
                            qty,
                            orderItem.OrderItemId,
                            customerId,
                            $"Giữ chỗ cho đơn hàng {order.OrderCode}",
                            ct);

                        await _orderRepository.AddStockReservationAsync(new StockReservation
                        {
                            OrderItemId = orderItem.OrderItemId,
                            WarehouseId = bin.WarehouseId,
                            LocationId = bin.LocationId,
                            VariantId = bin.VariantId,
                            Quantity = qty,
                            Status = ReservationStatuses.Active,
                            ExpiresAt = order.ExpiresAt,
                            CreatedAt = now
                        }, ct);
                    }
                }

                // Tạo Payment ở trạng thái Pending (COD chỉ chuyển sang Paid khi giao hàng thành công)
                await _orderRepository.AddPaymentAsync(new Payment
                {
                    OrderId = order.OrderId,
                    PaymentMethod = request.PaymentMethod,
                    Amount = order.TotalAmount,
                    PaymentStatus = PaymentStatuses.Pending,
                    PaidAt = null,
                    CreatedAt = now
                }, ct);

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    order.OrderId,
                    null,
                    null,
                    order.OrderStatus,
                    $"Khách hàng đặt đơn ({request.PaymentMethod})",
                    customerId,
                    now,
                    ct);

                if (_notificationService != null && isCod)
                {
                    await _notificationService.CreateForUserAsync(
                        customerId,
                        NotificationTypes.OrderConfirmed,
                        $"Đơn hàng {order.OrderCode} đã được xác nhận",
                        "Đơn hàng của bạn đã được tiếp nhận và đang chờ người bán xác nhận.",
                        $"/orders/{order.OrderId}",
                        sendCustomerEmailIfImportant: true,
                        ct);

                    var sellerUserIds = cartItems
                        .Select(c => c.Variant?.Product?.Shop?.Seller?.UserId)
                        .Where(uid => uid.HasValue)
                        .Select(uid => uid!.Value)
                        .Distinct();
                    foreach (var sellerUserId in sellerUserIds)
                    {
                        await _notificationService.CreateForUserAsync(
                            sellerUserId,
                            NotificationTypes.SellerNewOrder,
                            $"Đơn hàng mới {order.OrderCode}",
                            "Bạn có đơn hàng mới từ khách hàng, vui lòng kiểm tra và xác nhận.",
                            "/seller/orders",
                            cancellationToken: ct);
                    }
                }

                _orderRepository.RemoveCartItems(cartItems);
                await _unitOfWork.SaveChangesAsync(ct);

                createdOrderId = order.OrderId;
            }, cancellationToken);
        }
        catch (Exception ex) when (IsIdempotencyDuplicateException(ex))
        {
            var winnerOrder = await _orderRepository.GetByIdempotencyKeyAsync(customerId, normalizedKey, cancellationToken);
            if (winnerOrder != null)
            {
                return await _orderRepository.GetOrderDetailForCustomerAsync(customerId, winnerOrder.OrderId, cancellationToken)
                    ?? throw new NotFoundException("Order", winnerOrder.OrderId);
            }

            throw;
        }

        _cacheInvalidator?.InvalidateUser(customerId);

        return await _orderRepository.GetOrderDetailForCustomerAsync(customerId, createdOrderId, cancellationToken)
            ?? throw new NotFoundException("Order", createdOrderId);
    }

    public async Task<PagedResult<OrderListItemDto>> GetMyOrdersAsync(
        OrderQueryDto query,
        CancellationToken cancellationToken = default)
    {
        await _queryValidator.ValidateAndThrowAsync(query, cancellationToken);
        var customerId = RequireCurrentUserId();
        return await _orderRepository.GetCustomerOrdersPagedAsync(customerId, query, cancellationToken);
    }

    public async Task<OrderStatusCountsDto> GetMyOrderStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        var customerId = RequireCurrentUserId();
        return await _orderRepository.GetCustomerOrderStatusCountsAsync(customerId, cancellationToken);
    }

    public async Task<OrderDetailDto> GetMyOrderByIdAsync(
        long orderId,
        CancellationToken cancellationToken = default)
    {
        var customerId = RequireCurrentUserId();
        var detail = await _orderRepository.GetOrderDetailForCustomerAsync(customerId, orderId, cancellationToken)
            ?? throw new NotFoundException("Order", orderId);
        _trackingPositionService.PopulateOrderTracking(detail);
        return detail;
    }

    public async Task<PagedResult<OrderListItemDto>> GetAdminOrdersAsync(
        AdminOrderQueryDto query,
        CancellationToken cancellationToken = default)
    {
        return await _orderRepository.GetAdminOrdersPagedAsync(query, cancellationToken);
    }

    public async Task<OrderDetailDto> GetAdminOrderByIdAsync(
        long orderId,
        CancellationToken cancellationToken = default)
    {
        return await _orderRepository.GetAdminOrderDetailAsync(orderId, cancellationToken)
            ?? throw new NotFoundException("Order", orderId);
    }

    public async Task<OrderDetailDto> CancelMyOrderAsync(
        long orderId,
        CancelOrderRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _cancelValidator.ValidateAndThrowAsync(request, cancellationToken);
        var customerId = RequireCurrentUserId();
        var now = DateTime.UtcNow;
        var reason = request.Reason.Trim();

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var order = await _orderRepository.GetOrderWithDetailsForUpdateAsync(orderId, ct);
            if (order == null || order.CustomerId != customerId)
            {
                throw new NotFoundException("Order", orderId);
            }

            if (order.OrderStatus == OrderStatuses.Cancelled || order.OrderStatus == OrderStatuses.Expired)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Đơn hàng đang ở trạng thái '{order.OrderStatus}', không thể hủy thêm lần nữa.",
                    409);
            }

            if (order.SellerOrders.Any(so => SellerOrderStatuses.NonCancellable.Contains(so.Status) && so.Status != SellerOrderStatuses.Cancelled))
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    "Không thể hủy đơn hàng khi có đơn con đã bàn giao vận chuyển.",
                    409);
            }

            var orderItemIds = order.SellerOrders.SelectMany(so => so.Items).Select(i => i.OrderItemId).ToList();
            var activeReservations = await _orderRepository.GetActiveReservationsByOrderItemsAsync(orderItemIds, ct);

            foreach (var reservation in activeReservations)
            {
                await _inventoryLedgerService.ReleaseReservationAsync(
                    reservation.LocationId,
                    reservation.VariantId,
                    reservation.Quantity,
                    reservation.OrderItemId,
                    customerId,
                    $"Khách hủy đơn {order.OrderCode}: {reason}",
                    ct);

                reservation.Status = ReservationStatuses.Released;
                reservation.ResolvedAt = now;
            }

            var newlyCancelledSellerOrders = order.SellerOrders
                .Where(s => s.Status != SellerOrderStatuses.Cancelled)
                .ToList();

            var cancelledIssueCodes = new List<string>();
            var cancellingSellerOrderIds = newlyCancelledSellerOrders.Select(s => s.SellerOrderId).ToList();
            if (cancellingSellerOrderIds.Count > 0)
            {
                var linkedIssues = await _issueRepository.GetBySellerOrderIdsAsync(cancellingSellerOrderIds, ct);
                if (linkedIssues.Any(i => i.Status == IssueStatuses.Dispatched))
                {
                    throw new BusinessException(
                        ErrorCodes.InvalidStatusTransition,
                        "Không thể hủy đơn hàng vì có phiếu xuất kho đã hoàn tất xuất hàng.",
                        409);
                }

                foreach (var linkedIssue in linkedIssues.Where(i => i.Status != IssueStatuses.Cancelled))
                {
                    linkedIssue.Status = IssueStatuses.Cancelled;
                    cancelledIssueCodes.Add(linkedIssue.IssueCode);
                    var cancelNote = $"Tự động hủy do khách hủy đơn {order.OrderCode}: {reason}";
                    var combined = string.IsNullOrWhiteSpace(linkedIssue.Note)
                        ? cancelNote
                        : $"{linkedIssue.Note} | {cancelNote}";
                    linkedIssue.Note = combined.Length <= 500 ? combined : combined[..500];
                }
            }

            foreach (var so in newlyCancelledSellerOrders)
            {
                var prevSoStatus = so.Status;
                so.Status = SellerOrderStatuses.Cancelled;
                so.CancelReason = reason;
                so.CancelledBy = customerId;
                so.CancelledAt = now;
                so.UpdatedAt = now;

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    order.OrderId,
                    so.SellerOrderId,
                    prevSoStatus,
                    SellerOrderStatuses.Cancelled,
                    reason,
                    customerId,
                    now,
                    ct);
            }

            decimal createdRefundTotal = 0m;
            var paidPayment = order.Payments.FirstOrDefault(p =>
                p.PaymentMethod != PaymentMethods.COD &&
                (p.PaymentStatus == PaymentStatuses.Paid || p.PaymentStatus == PaymentStatuses.PartiallyRefunded));
            if (paidPayment != null)
            {
                var lockedPayment = await _refundRepository.GetPaymentForUpdateAsync(paidPayment.PaymentId, ct)
                    ?? paidPayment;
                var existingRefunds = await _refundRepository.GetTotalNonRejectedRefundsForPaymentAsync(lockedPayment.PaymentId, ct);
                var remainingRefundable = lockedPayment.Amount - existingRefunds;

                var allCancelled = order.SellerOrders.All(s => s.Status == SellerOrderStatuses.Cancelled);

                for (var idx = 0; idx < newlyCancelledSellerOrders.Count; idx++)
                {
                    var so = newlyCancelledSellerOrders[idx];
                    var isLastOfFullCancel = allCancelled && idx == newlyCancelledSellerOrders.Count - 1;
                    var netSoAmount = OrderRefundCalculator.ComputeSellerOrderNetPaid(order, so);
                    // Chỉ khi toàn bộ đơn tổng đều đã bị hủy, đơn con cuối cùng mới cộng phí ship (và gom sai số làm tròn <= 1đ nếu có)
                    decimal refundAmount;
                    if (isLastOfFullCancel)
                    {
                        var targetRefund = netSoAmount + order.ShippingFee;
                        var remaining = Math.Max(0m, remainingRefundable);
                        refundAmount = remaining > targetRefund && remaining - targetRefund <= 1m
                            ? remaining
                            : Math.Min(targetRefund, remaining);
                    }
                    else
                    {
                        refundAmount = Math.Min(netSoAmount, Math.Max(0m, remainingRefundable));
                    }
                    if (refundAmount <= 0) continue;

                    await _refundRepository.AddAsync(new Refund
                    {
                        PaymentId = lockedPayment.PaymentId,
                        SellerOrderId = so.SellerOrderId,
                        Amount = refundAmount,
                        Reason = $"Hoàn tiền do khách hủy đơn {order.OrderCode}: {reason}",
                        RefundStatus = RefundStatuses.Pending,
                        CreatedAt = now
                    }, ct);

                    createdRefundTotal += refundAmount;
                    remainingRefundable -= refundAmount;
                }
            }

            var prevOrderStatus = order.OrderStatus;
            order.OrderStatus = OrderStatuses.Cancelled;
            order.CancelReason = reason;
            order.CancelledBy = customerId;
            order.CancelledAt = now;
            order.UpdatedAt = now;

            if (_promotionService != null)
            {
                var cancelledItems = newlyCancelledSellerOrders
                    .SelectMany(so => so.Items)
                    .Select(i => (i.VariantId, i.UnitPrice, i.Quantity))
                    .ToList();
                await _promotionService.ReleasePromotionsForCancelledOrderAsync(
                    order.OrderId,
                    order.CreatedAt,
                    cancellingSellerOrderIds,
                    allSellerOrdersCancelled: true,
                    cancelledItems,
                    ct);
            }

            await _trackingEventWriter.WriteOrderStatusEventAsync(
                order.OrderId,
                null,
                prevOrderStatus,
                OrderStatuses.Cancelled,
                reason,
                customerId,
                now,
                ct);

            if (_notificationService != null)
            {
                await _notificationService.CreateForUserAsync(
                    customerId,
                    NotificationTypes.OrderCancelled,
                    $"Đơn hàng {order.OrderCode} đã bị hủy",
                    $"Lý do: {reason}",
                    $"/orders/{order.OrderId}",
                    sendCustomerEmailIfImportant: true,
                    ct);

                foreach (var so in newlyCancelledSellerOrders)
                {
                    if (so.Seller != null)
                    {
                        await _notificationService.CreateForUserAsync(
                            so.Seller.UserId,
                            NotificationTypes.SellerOrderCancelled,
                            $"Khách đã hủy đơn {order.OrderCode}",
                            $"Đơn con #{so.SellerOrderId} đã bị khách hàng hủy. Lý do: {reason}",
                            $"/seller/orders/{so.SellerOrderId}",
                            cancellationToken: ct);
                    }
                }

                if (cancelledIssueCodes.Count > 0)
                {
                    await _notificationService.CreateForRolesAsync(
                        [RoleNames.WarehouseStaff, RoleNames.WarehouseManager],
                        NotificationTypes.WarehouseIssueCancelled,
                        $"Phiếu xuất bị hủy do khách hủy đơn {order.OrderCode}",
                        $"Các phiếu xuất {string.Join(", ", cancelledIssueCodes)} đã tự động hủy. Vui lòng dừng soạn hàng.",
                        "/warehouse/issues",
                        ct);
                }

                if (createdRefundTotal > 0m)
                {
                    await _notificationService.CreateForRolesAsync(
                        [RoleNames.Admin],
                        NotificationTypes.AdminRefundPending,
                        $"Yêu cầu hoàn tiền mới cho đơn {order.OrderCode}",
                        $"Khách hàng đã hủy đơn đã thanh toán online. Tổng số tiền chờ duyệt hoàn: {createdRefundTotal:N0}₫.",
                        "/admin/refunds",
                        ct);
                }
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        _cacheInvalidator?.InvalidateUser(customerId);

        return await _orderRepository.GetOrderDetailForCustomerAsync(customerId, orderId, cancellationToken)
            ?? throw new NotFoundException("Order", orderId);
    }

    public async Task<PaymentDto> CreateCodPaymentAsync(
        long orderId,
        CreatePaymentRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _paymentValidator.ValidateAndThrowAsync(request, cancellationToken);
        var customerId = RequireCurrentUserId();
        var now = DateTime.UtcNow;
        var isCod = request.PaymentMethod == PaymentMethods.COD;

        Payment resultPayment = null!;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var order = await _orderRepository.GetOrderWithDetailsForUpdateAsync(orderId, ct);
            if (order == null || order.CustomerId != customerId)
            {
                throw new NotFoundException("Order", orderId);
            }

            if (order.OrderStatus == OrderStatuses.Cancelled || order.OrderStatus == OrderStatuses.Expired)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Không thể thanh toán đơn hàng đang ở trạng thái '{order.OrderStatus}'.",
                    409);
            }

            if (order.OrderStatus == OrderStatuses.PendingPayment &&
                order.ExpiresAt.HasValue &&
                order.ExpiresAt.Value <= now)
            {
                throw BusinessException.OrderExpired("Đơn hàng đã quá hạn thanh toán, vui lòng đặt đơn mới.");
            }

            if (order.Payments.Any(p => p.PaymentStatus == PaymentStatuses.Paid))
            {
                throw new BusinessException(
                    ErrorCodes.PaymentAlreadyProcessed,
                    "Đơn hàng này đã được thanh toán.",
                    409);
            }

            if (isCod && order.Payments.Any(p => p.PaymentMethod == PaymentMethods.COD && p.PaymentStatus == PaymentStatuses.Pending))
            {
                throw new BusinessException(
                    ErrorCodes.PaymentAlreadyProcessed,
                    "Đơn hàng này đã được xác nhận thanh toán COD.",
                    409);
            }

            // Với phương thức Online: nếu đã có Payment Pending cùng phương thức -> trả lại idempotent, không spam bản ghi mới
            if (!isCod)
            {
                var existingSameMethodPending = order.Payments
                    .OrderByDescending(p => p.CreatedAt)
                    .FirstOrDefault(p => p.PaymentMethod == request.PaymentMethod && p.PaymentStatus == PaymentStatuses.Pending);
                if (existingSameMethodPending != null)
                {
                    resultPayment = existingSameMethodPending;
                    return;
                }
            }

            // Đánh dấu Failed các bản ghi Pending cũ khác phương thức (nếu có) để mỗi đơn chỉ có tối đa 1 Payment Pending
            foreach (var stalePending in order.Payments.Where(p => p.PaymentStatus == PaymentStatuses.Pending))
            {
                stalePending.PaymentStatus = PaymentStatuses.Failed;
                stalePending.UpdatedAt = now;
            }

            var payment = new Payment
            {
                OrderId = order.OrderId,
                PaymentMethod = request.PaymentMethod,
                Amount = order.TotalAmount,
                PaymentStatus = PaymentStatuses.Pending,
                PaidAt = null,
                CreatedAt = now
            };

            await _orderRepository.AddPaymentAsync(payment, ct);
            if (isCod && order.OrderStatus == OrderStatuses.PendingPayment)
            {
                order.OrderStatus = OrderStatuses.Confirmed;
                order.ExpiresAt = null;
                order.UpdatedAt = now;
                await _orderRepository.AddStatusHistoryAsync(new OrderStatusHistory
                {
                    OrderId = order.OrderId,
                    FromStatus = OrderStatuses.PendingPayment,
                    ToStatus = OrderStatuses.Confirmed,
                    Reason = "Xác nhận thanh toán COD",
                    ChangedBy = customerId,
                    CreatedAt = now
                }, ct);

                if (_notificationService != null)
                {
                    await _notificationService.CreateForUserAsync(
                        customerId,
                        NotificationTypes.OrderConfirmed,
                        $"Đơn hàng {order.OrderCode} đã được xác nhận",
                        "Đơn hàng của bạn đã chuyển sang thanh toán COD và đang chờ người bán xác nhận.",
                        $"/orders/{order.OrderId}",
                        sendCustomerEmailIfImportant: true,
                        ct);

                    foreach (var sellerUserId in order.SellerOrders.Where(so => so.Seller != null).Select(so => so.Seller.UserId).Distinct())
                    {
                        await _notificationService.CreateForUserAsync(
                            sellerUserId,
                            NotificationTypes.SellerNewOrder,
                            $"Đơn hàng mới {order.OrderCode}",
                            "Bạn có đơn hàng mới từ khách hàng (COD), vui lòng kiểm tra và xác nhận.",
                            "/seller/orders",
                            cancellationToken: ct);
                    }
                }
            }
            await _unitOfWork.SaveChangesAsync(ct);
            resultPayment = payment;
        }, cancellationToken);

        return MapPaymentDto(resultPayment);
    }

    public async Task<PaymentDto> ProcessPaymentCallbackAsync(
        string provider,
        PaymentCallbackRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Thiếu tên cổng thanh toán (provider).", 400);
        }

        if (request.OrderId <= 0 || string.IsNullOrWhiteSpace(request.TransactionCode) || request.TransactionCode.Length > 100)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Dữ liệu callback thanh toán không hợp lệ.", 400);
        }

        var userId = RequireCurrentUserId();
        var isAdmin = _currentUser.IsInRole(RoleNames.Admin);
        var now = DateTime.UtcNow;
        var txCode = request.TransactionCode.Trim();
        var normalizedProvider = provider.Trim();

        Payment resultPayment = null!;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var order = await _orderRepository.GetOrderWithDetailsForUpdateAsync(request.OrderId, ct);
            if (order == null || (!isAdmin && order.CustomerId != userId))
            {
                throw new NotFoundException("Order", request.OrderId);
            }

            if (order.OrderStatus == OrderStatuses.Cancelled || order.OrderStatus == OrderStatuses.Expired)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Không thể xử lý callback thanh toán cho đơn ở trạng thái '{order.OrderStatus}'.",
                    409);
            }

            // Idempotent: nếu đơn đã được thanh toán (Paid) trước đó và callback báo thành công -> trả lại bản ghi đã Paid
            var alreadyPaid = order.Payments
                .OrderByDescending(p => p.PaidAt ?? p.CreatedAt)
                .FirstOrDefault(p => p.PaymentStatus == PaymentStatuses.Paid);
            if (alreadyPaid != null && request.Success)
            {
                resultPayment = alreadyPaid;
                return;
            }

            if (order.OrderStatus == OrderStatuses.PendingPayment &&
                order.ExpiresAt.HasValue &&
                order.ExpiresAt.Value <= now)
            {
                throw BusinessException.OrderExpired("Đơn hàng đã quá hạn thanh toán.");
            }

            var targetPayment = request.PaymentId.HasValue
                ? order.Payments.FirstOrDefault(p => p.PaymentId == request.PaymentId.Value)
                : order.Payments
                    .OrderByDescending(p => p.CreatedAt)
                    .FirstOrDefault(p => p.PaymentMethod != PaymentMethods.COD && p.PaymentStatus == PaymentStatuses.Pending);

            if (targetPayment == null || targetPayment.PaymentMethod == PaymentMethods.COD)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    "Không tìm thấy giao dịch thanh toán trực tuyến đang chờ xử lý cho đơn hàng này.",
                    409);
            }

            if (targetPayment.PaymentStatus == PaymentStatuses.Paid)
            {
                resultPayment = targetPayment;
                return;
            }

            if (request.Success)
            {
                targetPayment.PaymentStatus = PaymentStatuses.Paid;
                targetPayment.TransactionCode = txCode;
                targetPayment.PaidAt = now;
                targetPayment.UpdatedAt = now;

                if (order.OrderStatus == OrderStatuses.PendingPayment)
                {
                    order.OrderStatus = OrderStatuses.Confirmed;
                    order.ExpiresAt = null;
                    order.UpdatedAt = now;

                    await _orderRepository.AddStatusHistoryAsync(new OrderStatusHistory
                    {
                        OrderId = order.OrderId,
                        FromStatus = OrderStatuses.PendingPayment,
                        ToStatus = OrderStatuses.Confirmed,
                        Reason = $"Thanh toán trực tuyến thành công qua {normalizedProvider} (Mã GD: {txCode})",
                        ChangedBy = userId,
                        CreatedAt = now
                    }, ct);

                    if (_notificationService != null)
                    {
                        await _notificationService.CreateForUserAsync(
                            order.CustomerId,
                            NotificationTypes.OrderConfirmed,
                            $"Thanh toán đơn hàng {order.OrderCode} thành công",
                            $"Đơn hàng của bạn đã thanh toán thành công qua {normalizedProvider} (Mã GD: {txCode}) và đang chờ người bán xác nhận.",
                            $"/orders/{order.OrderId}",
                            sendCustomerEmailIfImportant: true,
                            ct);

                        foreach (var sellerUserId in order.SellerOrders.Where(so => so.Seller != null).Select(so => so.Seller.UserId).Distinct())
                        {
                            await _notificationService.CreateForUserAsync(
                                sellerUserId,
                                NotificationTypes.SellerNewOrder,
                                $"Đơn hàng mới {order.OrderCode} (đã thanh toán)",
                                $"Khách hàng đã hoàn tất thanh toán qua {normalizedProvider}, vui lòng kiểm tra và xác nhận đơn.",
                                "/seller/orders",
                                cancellationToken: ct);
                        }
                    }
                }
            }
            else
            {
                targetPayment.PaymentStatus = PaymentStatuses.Failed;
                targetPayment.TransactionCode = txCode;
                targetPayment.UpdatedAt = now;
            }

            await _unitOfWork.SaveChangesAsync(ct);
            resultPayment = targetPayment;
        }, cancellationToken);

        return MapPaymentDto(resultPayment);
    }

    public async Task<int> ExpireOverdueOrdersAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var expiredOrders = await _orderRepository.GetExpiredPendingOrdersAsync(now, cancellationToken);
        if (expiredOrders.Count == 0) return 0;

        var count = 0;
        foreach (var candidate in expiredOrders)
        {
            var expiredInTx = false;
            await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                // Khóa dòng Order trong transaction và kiểm tra lại trạng thái mới nhất (chống race với Pay/Cancel)
                var order = await _orderRepository.GetOrderWithDetailsForUpdateAsync(candidate.OrderId, ct);
                if (order == null ||
                    order.OrderStatus != OrderStatuses.PendingPayment ||
                    !order.ExpiresAt.HasValue ||
                    order.ExpiresAt.Value > now ||
                    order.Payments.Any(p => p.PaymentStatus == PaymentStatuses.Paid))
                {
                    return;
                }

                var itemIds = order.SellerOrders.SelectMany(so => so.Items).Select(i => i.OrderItemId).ToList();
                var reservations = await _orderRepository.GetActiveReservationsByOrderItemsAsync(itemIds, ct);

                foreach (var res in reservations)
                {
                    await _inventoryLedgerService.ReleaseReservationAsync(
                        res.LocationId,
                        res.VariantId,
                        res.Quantity,
                        res.OrderItemId,
                        null,
                        $"Tự động nhả giữ chỗ do đơn {order.OrderCode} quá hạn thanh toán",
                        ct);

                    res.Status = ReservationStatuses.Expired;
                    res.ResolvedAt = now;
                }

                foreach (var so in order.SellerOrders.Where(s => s.Status == SellerOrderStatuses.Pending))
                {
                    so.Status = SellerOrderStatuses.Cancelled;
                    so.CancelReason = "Đơn hàng hết hạn thanh toán";
                    so.CancelledAt = now;
                    so.UpdatedAt = now;
                }

                foreach (var pendingPayment in order.Payments.Where(p => p.PaymentStatus == PaymentStatuses.Pending))
                {
                    pendingPayment.PaymentStatus = PaymentStatuses.Failed;
                    pendingPayment.UpdatedAt = now;
                }

                var prevStatus = order.OrderStatus;
                order.OrderStatus = OrderStatuses.Expired;
                order.UpdatedAt = now;

                if (_promotionService != null)
                {
                    var expiredItems = order.SellerOrders
                        .SelectMany(so => so.Items)
                        .Select(i => (i.VariantId, i.UnitPrice, i.Quantity))
                        .ToList();
                    await _promotionService.ReleasePromotionsForCancelledOrderAsync(
                        order.OrderId,
                        order.CreatedAt,
                        order.SellerOrders.Select(s => s.SellerOrderId).ToList(),
                        allSellerOrdersCancelled: true,
                        expiredItems,
                        ct);
                }

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    order.OrderId,
                    null,
                    prevStatus,
                    OrderStatuses.Expired,
                    "Hệ thống tự động hủy đơn quá hạn thanh toán",
                    null,
                    now,
                    ct);

                if (_notificationService != null)
                {
                    await _notificationService.CreateForUserAsync(
                        order.CustomerId,
                        NotificationTypes.OrderExpired,
                        $"Đơn hàng {order.OrderCode} đã hết hạn thanh toán",
                        "Đơn hàng đã tự động hủy do quá thời gian thanh toán quy định.",
                        $"/orders/{order.OrderId}",
                        cancellationToken: ct);
                }

                await _unitOfWork.SaveChangesAsync(ct);
                expiredInTx = true;
            }, cancellationToken);

            if (expiredInTx) count++;
        }

        return count;
    }

    public async Task<OrderTrackingDto> GetMyOrderTrackingAsync(
        long orderId,
        CancellationToken cancellationToken = default)
    {
        var detail = await GetMyOrderByIdAsync(orderId, cancellationToken);
        return new OrderTrackingDto
        {
            OrderId = detail.OrderId,
            OrderCode = detail.OrderCode,
            OrderStatus = detail.OrderStatus,
            CreatedAt = detail.CreatedAt,
            Packages = detail.SellerOrders
                .Select(so => BuildTrackingPackage(detail, so))
                .ToList()
        };
    }

    public async Task<OrderDetailDto> CancelMySellerOrderAsync(
        long orderId,
        long sellerOrderId,
        CancelOrderRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _cancelValidator.ValidateAndThrowAsync(request, cancellationToken);
        var customerId = RequireCurrentUserId();
        var now = DateTime.UtcNow;
        var reason = request.Reason.Trim();

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var order = await _orderRepository.GetOrderWithDetailsForUpdateAsync(orderId, ct);
            if (order == null || order.CustomerId != customerId)
            {
                throw new NotFoundException("Order", orderId);
            }

            var sellerOrder = order.SellerOrders.FirstOrDefault(so => so.SellerOrderId == sellerOrderId)
                ?? throw new NotFoundException("SellerOrder", sellerOrderId);

            if (SellerOrderStatuses.NonCancellable.Contains(sellerOrder.Status))
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Không thể hủy gói hàng đang ở trạng thái '{sellerOrder.Status}'.",
                    409);
            }

            var itemIds = sellerOrder.Items.Select(i => i.OrderItemId).ToList();
            var activeReservations = await _orderRepository.GetActiveReservationsByOrderItemsAsync(itemIds, ct);

            foreach (var reservation in activeReservations)
            {
                await _inventoryLedgerService.ReleaseReservationAsync(
                    reservation.LocationId,
                    reservation.VariantId,
                    reservation.Quantity,
                    reservation.OrderItemId,
                    customerId,
                    $"Khách hủy gói hàng #{sellerOrder.SellerOrderId} của đơn {order.OrderCode}: {reason}",
                    ct);

                reservation.Status = ReservationStatuses.Released;
                reservation.ResolvedAt = now;
            }

            var linkedIssues = await _issueRepository.GetBySellerOrderIdsAsync([sellerOrder.SellerOrderId], ct);
            if (linkedIssues.Any(i => i.Status == IssueStatuses.Dispatched))
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    "Không thể hủy gói hàng vì phiếu xuất kho đã hoàn tất xuất hàng.",
                    409);
            }

            var cancelledIssueCodes = new List<string>();
            foreach (var linkedIssue in linkedIssues.Where(i => i.Status != IssueStatuses.Cancelled))
            {
                linkedIssue.Status = IssueStatuses.Cancelled;
                cancelledIssueCodes.Add(linkedIssue.IssueCode);
                var cancelNote = $"Tự động hủy do khách hủy gói hàng #{sellerOrder.SellerOrderId}: {reason}";
                var combined = string.IsNullOrWhiteSpace(linkedIssue.Note)
                    ? cancelNote
                    : $"{linkedIssue.Note} | {cancelNote}";
                linkedIssue.Note = combined.Length <= 500 ? combined : combined[..500];
            }

            var prevSoStatus = sellerOrder.Status;
            sellerOrder.Status = SellerOrderStatuses.Cancelled;
            sellerOrder.CancelReason = reason;
            sellerOrder.CancelledBy = customerId;
            sellerOrder.CancelledAt = now;
            sellerOrder.UpdatedAt = now;

            await _trackingEventWriter.WriteOrderStatusEventAsync(
                order.OrderId,
                sellerOrder.SellerOrderId,
                prevSoStatus,
                SellerOrderStatuses.Cancelled,
                reason,
                customerId,
                now,
                ct);

            decimal createdRefundAmount = 0m;
            var paidPayment = order.Payments.FirstOrDefault(p =>
                p.PaymentMethod != PaymentMethods.COD &&
                (p.PaymentStatus == PaymentStatuses.Paid || p.PaymentStatus == PaymentStatuses.PartiallyRefunded));
            if (paidPayment != null)
            {
                var lockedPayment = await _refundRepository.GetPaymentForUpdateAsync(paidPayment.PaymentId, ct)
                    ?? paidPayment;
                var existingRefunds = await _refundRepository.GetTotalNonRejectedRefundsForPaymentAsync(lockedPayment.PaymentId, ct);
                var remainingRefundable = Math.Max(0m, lockedPayment.Amount - existingRefunds);
                var allCancelled = order.SellerOrders.All(s => s.Status == SellerOrderStatuses.Cancelled);
                var netSoAmount = OrderRefundCalculator.ComputeSellerOrderNetPaid(order, sellerOrder);
                decimal refundAmount;
                if (allCancelled)
                {
                    var targetRefund = netSoAmount + order.ShippingFee;
                    refundAmount = remainingRefundable > targetRefund && remainingRefundable - targetRefund <= 1m
                        ? remainingRefundable
                        : Math.Min(targetRefund, remainingRefundable);
                }
                else
                {
                    refundAmount = Math.Min(netSoAmount, remainingRefundable);
                }
                if (refundAmount > 0)
                {
                    await _refundRepository.AddAsync(new Refund
                    {
                        PaymentId = lockedPayment.PaymentId,
                        SellerOrderId = sellerOrder.SellerOrderId,
                        Amount = refundAmount,
                        Reason = $"Hoàn tiền do khách hủy gói hàng #{sellerOrder.SellerOrderId}: {reason}",
                        RefundStatus = RefundStatuses.Pending,
                        CreatedAt = now
                    }, ct);
                    createdRefundAmount = refundAmount;
                }
            }

            var nextOrderStatus = OrderStatusCalculator.ComputeAggregateOrderStatus(order);
            if (_promotionService != null)
            {
                var allCancelled = order.SellerOrders.All(s => s.Status == SellerOrderStatuses.Cancelled);
                var cancelledItems = sellerOrder.Items
                    .Select(i => (i.VariantId, i.UnitPrice, i.Quantity))
                    .ToList();
                await _promotionService.ReleasePromotionsForCancelledOrderAsync(
                    order.OrderId,
                    order.CreatedAt,
                    [sellerOrder.SellerOrderId],
                    allCancelled,
                    cancelledItems,
                    ct);
            }

            if (nextOrderStatus != order.OrderStatus)
            {
                var prevOrderStatus = order.OrderStatus;
                order.OrderStatus = nextOrderStatus;
                order.UpdatedAt = now;
                if (nextOrderStatus == OrderStatuses.Cancelled)
                {
                    order.CancelReason = reason;
                    order.CancelledBy = customerId;
                    order.CancelledAt = now;
                }

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    order.OrderId,
                    null,
                    prevOrderStatus,
                    nextOrderStatus,
                    $"Đồng bộ từ hủy gói hàng #{sellerOrder.SellerOrderId}",
                    customerId,
                    now,
                    ct);
            }

            if (_notificationService != null)
            {
                await _notificationService.CreateForUserAsync(
                    customerId,
                    NotificationTypes.OrderCancelled,
                    $"Đã hủy kiện hàng của đơn {order.OrderCode}",
                    $"Kiện hàng #{sellerOrder.SellerOrderId} đã được hủy. Lý do: {reason}",
                    $"/orders/{order.OrderId}",
                    sendCustomerEmailIfImportant: true,
                    ct);

                if (sellerOrder.Seller != null)
                {
                    await _notificationService.CreateForUserAsync(
                        sellerOrder.Seller.UserId,
                        NotificationTypes.SellerOrderCancelled,
                        $"Khách đã hủy kiện hàng #{sellerOrder.SellerOrderId}",
                        $"Đơn {order.OrderCode}: khách hàng đã hủy kiện. Lý do: {reason}",
                        $"/seller/orders/{sellerOrder.SellerOrderId}",
                        cancellationToken: ct);
                }

                if (cancelledIssueCodes.Count > 0)
                {
                    await _notificationService.CreateForRolesAsync(
                        [RoleNames.WarehouseStaff, RoleNames.WarehouseManager],
                        NotificationTypes.WarehouseIssueCancelled,
                        $"Phiếu xuất bị hủy do khách hủy kiện #{sellerOrder.SellerOrderId}",
                        $"Các phiếu xuất {string.Join(", ", cancelledIssueCodes)} (đơn {order.OrderCode}) đã tự động hủy. Vui lòng dừng soạn hàng.",
                        "/warehouse/issues",
                        ct);
                }

                if (createdRefundAmount > 0m)
                {
                    await _notificationService.CreateForRolesAsync(
                        [RoleNames.Admin],
                        NotificationTypes.AdminRefundPending,
                        $"Yêu cầu hoàn tiền mới cho đơn {order.OrderCode}",
                        $"Khách hàng đã hủy kiện #{sellerOrder.SellerOrderId} (đã thanh toán). Số tiền chờ duyệt hoàn: {createdRefundAmount:N0}₫.",
                        "/admin/refunds",
                        ct);
                }
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        _cacheInvalidator?.InvalidateUser(customerId);

        return await GetMyOrderByIdAsync(orderId, cancellationToken);
    }

    public async Task<OrderDetailDto> ConfirmReceivedAsync(
        long orderId,
        long sellerOrderId,
        CancellationToken cancellationToken = default)
    {
        var customerId = RequireCurrentUserId();
        var now = DateTime.UtcNow;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var order = await _orderRepository.GetOrderWithDetailsForUpdateAsync(orderId, ct);
            if (order == null || order.CustomerId != customerId)
            {
                throw new NotFoundException("Order", orderId);
            }

            var sellerOrder = order.SellerOrders.FirstOrDefault(so => so.SellerOrderId == sellerOrderId)
                ?? throw new NotFoundException("SellerOrder", sellerOrderId);

            if (sellerOrder.Status != SellerOrderStatuses.Delivered)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể xác nhận đã nhận hàng khi kiện hàng đang ở trạng thái 'Delivered' (hiện tại: '{sellerOrder.Status}').",
                    409);
            }

            var hasActiveReturn = sellerOrder.ReturnRequests != null && sellerOrder.ReturnRequests.Any(r =>
                r.Status == ReturnStatuses.Requested ||
                r.Status == ReturnStatuses.Approved ||
                r.Status == ReturnStatuses.ItemsReceived ||
                r.Status == ReturnStatuses.Inspected);
            if (hasActiveReturn)
            {
                throw new BusinessException(
                    ErrorCodes.BusinessRuleViolation,
                    "Không thể xác nhận đã nhận hàng khi kiện hàng đang có yêu cầu trả hàng chưa hoàn tất.",
                    409);
            }

            sellerOrder.Status = SellerOrderStatuses.Completed;
            sellerOrder.UpdatedAt = now;

            await _trackingEventWriter.WriteOrderStatusEventAsync(
                order.OrderId,
                sellerOrder.SellerOrderId,
                SellerOrderStatuses.Delivered,
                SellerOrderStatuses.Completed,
                "Khách hàng xác nhận đã nhận hàng",
                customerId,
                now,
                ct);

            var nextOrderStatus = OrderStatusCalculator.ComputeAggregateOrderStatus(order);
            if (nextOrderStatus != order.OrderStatus)
            {
                var prevOrderStatus = order.OrderStatus;
                order.OrderStatus = nextOrderStatus;
                order.UpdatedAt = now;

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    order.OrderId,
                    null,
                    prevOrderStatus,
                    nextOrderStatus,
                    "Khách hàng xác nhận đã nhận hàng",
                    customerId,
                    now,
                    ct);
            }

            if (_notificationService != null && sellerOrder.Seller != null)
            {
                await _notificationService.CreateForUserAsync(
                    sellerOrder.Seller.UserId,
                    NotificationTypes.SellerOrderCompleted,
                    $"Khách đã xác nhận nhận hàng - đơn {order.OrderCode}",
                    $"Kiện hàng #{sellerOrder.SellerOrderId} đã hoàn tất và sẵn sàng cho kỳ đối soát.",
                    $"/seller/orders/{sellerOrder.SellerOrderId}",
                    cancellationToken: ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await GetMyOrderByIdAsync(orderId, cancellationToken);
    }

    public async Task<int> AutoCompleteDeliveredOrdersAsync(CancellationToken cancellationToken = default)
    {
        var autoCompleteDays = double.TryParse(
            _configuration?["Order:AutoCompleteDays"],
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var parsedDays) && parsedDays > 0
            ? parsedDays
            : 7.0;

        var timeScale = double.TryParse(
            _configuration?["Tracking:TimeScale"],
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var parsedScale) && parsedScale > 0
            ? parsedScale
            : 1.0;

        var now = DateTime.UtcNow;
        var cutoffUtc = now - TimeSpan.FromDays(autoCompleteDays / timeScale);
        var candidates = await _orderRepository.GetDeliveredSellerOrdersOlderThanAsync(cutoffUtc, cancellationToken);
        var count = 0;

        foreach (var candidate in candidates)
        {
            if (candidate.Status != SellerOrderStatuses.Delivered)
            {
                continue;
            }

            var completedInTx = false;
            await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var lockedOrder = await _orderRepository.GetOrderWithDetailsForUpdateAsync(candidate.OrderId, ct);
                var sellerOrder = lockedOrder?.SellerOrders.FirstOrDefault(so => so.SellerOrderId == candidate.SellerOrderId);
                if (lockedOrder == null || sellerOrder == null || sellerOrder.Status != SellerOrderStatuses.Delivered)
                {
                    return;
                }

                var hasOpenReturn = sellerOrder.ReturnRequests != null && sellerOrder.ReturnRequests.Any(r =>
                    r.Status == ReturnStatuses.Requested ||
                    r.Status == ReturnStatuses.Approved ||
                    r.Status == ReturnStatuses.ItemsReceived ||
                    r.Status == ReturnStatuses.Inspected);
                if (hasOpenReturn)
                {
                    return;
                }

                sellerOrder.Status = SellerOrderStatuses.Completed;
                sellerOrder.UpdatedAt = now;

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    sellerOrder.OrderId,
                    sellerOrder.SellerOrderId,
                    SellerOrderStatuses.Delivered,
                    SellerOrderStatuses.Completed,
                    $"Hệ thống tự động hoàn tất sau {autoCompleteDays:0.#} ngày kể từ khi giao thành công",
                    null,
                    now,
                    ct);

                var nextOrderStatus = OrderStatusCalculator.ComputeAggregateOrderStatus(lockedOrder);
                if (nextOrderStatus != lockedOrder.OrderStatus)
                {
                    var prevOrderStatus = lockedOrder.OrderStatus;
                    lockedOrder.OrderStatus = nextOrderStatus;
                    lockedOrder.UpdatedAt = now;

                    await _trackingEventWriter.WriteOrderStatusEventAsync(
                        sellerOrder.OrderId,
                        null,
                        prevOrderStatus,
                        nextOrderStatus,
                        "Hệ thống tự động hoàn tất đơn hàng",
                        null,
                        now,
                        ct);
                }

                if (_notificationService != null && sellerOrder.Seller != null)
                {
                    await _notificationService.CreateForUserAsync(
                        sellerOrder.Seller.UserId,
                        NotificationTypes.SellerOrderCompleted,
                        $"Đơn con #{sellerOrder.SellerOrderId} đã tự động hoàn tất",
                        $"Đơn {sellerOrder.Order.OrderCode} đã tự động chuyển sang Hoàn tất sau {autoCompleteDays:0.#} ngày kể từ khi giao thành công.",
                        $"/seller/orders/{sellerOrder.SellerOrderId}",
                        cancellationToken: ct);
                }

                await _unitOfWork.SaveChangesAsync(ct);
                completedInTx = true;
            }, cancellationToken);

            if (completedInTx) count++;
        }

        return count;
    }

    private static OrderTrackingPackageDto BuildTrackingPackage(OrderDetailDto order, OrderSellerOrderDto so)
    {
        var relevantHistories = order.StatusHistories
            .Where(h => h.SellerOrderId == so.SellerOrderId || h.SellerOrderId == null)
            .Select(h => new MergedTrackingEventDto
            {
                Source = "OrderStatus",
                Code = h.ToStatus,
                Title = MapStatusToVietnameseTitle(h.ToStatus),
                Description = h.Reason,
                EventTime = h.CreatedAt,
                ActorUserId = h.ChangedBy
            });

        var shipmentEvents = (so.Shipment?.TrackingEvents ?? new List<DTOs.Shipping.ShipmentTrackingEventDto>())
            .Select(e => new MergedTrackingEventDto
            {
                Source = "Shipment",
                Code = e.Milestone,
                Title = e.Title,
                Description = e.Description,
                LocationName = e.LocationName,
                Latitude = e.Latitude,
                Longitude = e.Longitude,
                EventTime = e.EventTime
            });

        var timeline = relevantHistories
            .Concat(shipmentEvents)
            .OrderByDescending(e => e.EventTime)
            .ToList();

        var (stepIndex, stepKey) = so.Status switch
        {
            SellerOrderStatuses.Pending => (0, "Placed"),
            SellerOrderStatuses.Confirmed => (1, "Confirmed"),
            SellerOrderStatuses.Preparing or SellerOrderStatuses.ReadyToShip => (2, "Preparing"),
            SellerOrderStatuses.Shipped or SellerOrderStatuses.DeliveryFailed => (3, "Shipping"),
            SellerOrderStatuses.Delivered or SellerOrderStatuses.Completed => (4, "Delivered"),
            SellerOrderStatuses.Returned => (3, "Returned"),
            SellerOrderStatuses.Cancelled => (0, "Cancelled"),
            _ => (0, "Placed")
        };

        var isCancelled = so.Status == SellerOrderStatuses.Cancelled;
        var stepDefs = new (string Key, string Label, int Index)[]
        {
            ("Placed", "Đã đặt", 0),
            ("Confirmed", "Đã xác nhận", 1),
            ("Preparing", "Đang chuẩn bị", 2),
            ("Shipping", "Đang giao", 3),
            ("Delivered", "Đã giao", 4)
        };

        var steps = stepDefs.Select(def => new OrderTrackingStepDto
        {
            Key = def.Key,
            Label = def.Label,
            IsCompleted = !isCancelled && (stepIndex > def.Index || (stepIndex == def.Index && def.Index == 4)),
            IsCurrent = !isCancelled && stepIndex == def.Index,
            CompletedAt = ResolveStepTime(def.Key, order, so)
        }).ToList();

        return new OrderTrackingPackageDto
        {
            SellerOrderId = so.SellerOrderId,
            SellerId = so.SellerId,
            SellerBusinessName = so.SellerBusinessName,
            Status = so.Status,
            CarrierCode = so.Shipment?.CarrierCode,
            CarrierName = so.Shipment?.CarrierName,
            TrackingNumber = so.Shipment?.TrackingNumber,
            ShippingStatus = so.Shipment?.ShippingStatus,
            ShippedAt = so.Shipment?.ShippedAt,
            EstimatedDeliveryAt = so.EstimatedDeliveryAt,
            DeliveredAt = so.Shipment?.DeliveredAt,
            DeliveryAttempts = so.Shipment?.DeliveryAttempts ?? 0,
            FailedReason = so.Shipment?.FailedReason,
            Warehouse = so.Warehouse,
            Destination = so.Destination,
            EstimatedPosition = so.EstimatedPosition,
            IsEstimated = so.IsEstimated,
            CurrentStepKey = stepKey,
            CurrentStepIndex = stepIndex,
            Steps = steps,
            Items = so.Items,
            Timeline = timeline
        };
    }

    private static DateTime? ResolveStepTime(string stepKey, OrderDetailDto order, OrderSellerOrderDto so)
    {
        return stepKey switch
        {
            "Placed" => order.CreatedAt,
            "Confirmed" => order.StatusHistories
                .Where(h => (h.SellerOrderId == so.SellerOrderId || h.SellerOrderId == null) &&
                            (h.ToStatus == SellerOrderStatuses.Confirmed || h.ToStatus == OrderStatuses.Confirmed))
                .OrderBy(h => h.CreatedAt)
                .Select(h => (DateTime?)h.CreatedAt)
                .FirstOrDefault(),
            "Preparing" => order.StatusHistories
                .Where(h => h.SellerOrderId == so.SellerOrderId &&
                            (h.ToStatus == SellerOrderStatuses.Preparing || h.ToStatus == SellerOrderStatuses.ReadyToShip))
                .OrderBy(h => h.CreatedAt)
                .Select(h => (DateTime?)h.CreatedAt)
                .FirstOrDefault(),
            "Shipping" => so.Shipment?.ShippedAt ?? order.StatusHistories
                .Where(h => h.SellerOrderId == so.SellerOrderId && h.ToStatus == SellerOrderStatuses.Shipped)
                .OrderBy(h => h.CreatedAt)
                .Select(h => (DateTime?)h.CreatedAt)
                .FirstOrDefault(),
            "Delivered" => so.Shipment?.DeliveredAt ?? order.StatusHistories
                .Where(h => h.SellerOrderId == so.SellerOrderId &&
                            (h.ToStatus == SellerOrderStatuses.Delivered || h.ToStatus == SellerOrderStatuses.Completed))
                .OrderBy(h => h.CreatedAt)
                .Select(h => (DateTime?)h.CreatedAt)
                .FirstOrDefault(),
            _ => null
        };
    }

    private static string MapStatusToVietnameseTitle(string status) => status switch
    {
        OrderStatuses.PendingPayment => "Đơn hàng chờ thanh toán",
        SellerOrderStatuses.Confirmed => "Đơn hàng đã được xác nhận",
        SellerOrderStatuses.Preparing => "Kho đang soạn hàng",
        SellerOrderStatuses.ReadyToShip => "Đơn hàng đã đóng gói sẵn sàng giao",
        SellerOrderStatuses.Shipped => "Đơn hàng đã xuất kho bàn giao vận chuyển",
        SellerOrderStatuses.Delivered => "Giao hàng thành công",
        SellerOrderStatuses.Completed => "Đơn hàng đã hoàn tất",
        SellerOrderStatuses.DeliveryFailed => "Giao hàng không thành công",
        SellerOrderStatuses.Returned => "Đơn hàng đang hoàn về kho",
        SellerOrderStatuses.Cancelled => "Đơn hàng đã bị hủy",
        OrderStatuses.Expired => "Đơn hàng hết hạn thanh toán",
        OrderStatuses.PartiallyShipped => "Đơn hàng đang được giao từng phần",
        _ => $"Cập nhật trạng thái: {status}"
    };

    private static PaymentDto MapPaymentDto(Payment payment) => new()
    {
        PaymentId = payment.PaymentId,
        OrderId = payment.OrderId,
        PaymentMethod = payment.PaymentMethod,
        Amount = payment.Amount,
        PaymentStatus = payment.PaymentStatus,
        TransactionCode = payment.TransactionCode,
        PaidAt = payment.PaidAt,
        CreatedAt = payment.CreatedAt
    };

    private static bool IsIdempotencyDuplicateException(Exception ex)
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            if (current.Message.Contains("UQ_Orders_Customer_Idempotency", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("IX_Orders_CustomerId_IdempotencyKey", StringComparison.OrdinalIgnoreCase) ||
                (current.Message.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase) &&
                 current.Message.Contains("Idempotency", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    private long RequireCurrentUserId()
    {
        return _currentUser.UserId ?? throw BusinessException.Unauthorized();
    }

    private static string GenerateOrderCode()
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        return $"ORD-{stamp}-{suffix}";
    }
}
