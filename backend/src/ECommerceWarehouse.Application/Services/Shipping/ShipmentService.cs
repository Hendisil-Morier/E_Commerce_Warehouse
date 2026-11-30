using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Shipping;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;
using Microsoft.Extensions.Configuration;

namespace ECommerceWarehouse.Application.Services;

public class ShipmentService : IShipmentService
{
    private readonly IShipmentRepository _shipmentRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IValidator<ShipmentQueryDto> _queryValidator;
    private readonly IValidator<CreateShipmentRequestDto> _createValidator;
    private readonly IValidator<UpdateShipmentStatusRequestDto> _updateStatusValidator;
    private readonly ITrackingPositionService _trackingPositionService;
    private readonly ITrackingEventWriter _trackingEventWriter;
    private readonly IConfiguration? _configuration;
    private readonly INotificationService? _notificationService;

    public ShipmentService(
        IShipmentRepository shipmentRepository,
        IOrderRepository orderRepository,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IValidator<ShipmentQueryDto> queryValidator,
        IValidator<CreateShipmentRequestDto> createValidator,
        IValidator<UpdateShipmentStatusRequestDto> updateStatusValidator,
        ITrackingPositionService? trackingPositionService = null,
        ITrackingEventWriter? trackingEventWriter = null,
        IConfiguration? configuration = null,
        INotificationService? notificationService = null)
    {
        _shipmentRepository = shipmentRepository;
        _orderRepository = orderRepository;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _queryValidator = queryValidator;
        _createValidator = createValidator;
        _updateStatusValidator = updateStatusValidator;
        _trackingPositionService = trackingPositionService ?? new TrackingPositionService(configuration);
        _trackingEventWriter = trackingEventWriter ?? new TrackingEventWriter(orderRepository, shipmentRepository);
        _configuration = configuration;
        _notificationService = notificationService;
    }

    public async Task<List<CarrierDto>> GetActiveCarriersAsync(CancellationToken cancellationToken = default)
        => await _shipmentRepository.GetActiveCarriersAsync(cancellationToken);

    public async Task<List<CarrierDto>> GetAllCarriersAsync(CancellationToken cancellationToken = default)
        => await _shipmentRepository.GetAllCarriersAsync(cancellationToken);

    public async Task<CarrierDto> CreateCarrierAsync(UpsertCarrierRequestDto request, CancellationToken cancellationToken = default)
    {
        var code = request.CarrierCode?.Trim().ToUpperInvariant() ?? string.Empty;
        var name = request.CarrierName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(name))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "MÃ£ vÃ  tÃªn Ä‘Æ¡n vá»‹ váº­n chuyá»ƒn khÃ´ng Ä‘Æ°á»£c Ä‘á»ƒ trá»‘ng.", 400);
        }

        if (await _shipmentRepository.CarrierCodeExistsAsync(code, null, cancellationToken))
        {
            throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"MÃ£ Ä‘Æ¡n vá»‹ váº­n chuyá»ƒn '{code}' Ä‘Ã£ tá»“n táº¡i.", 409);
        }

        var carrier = new Domain.Entities.Review.Carrier
        {
            CarrierCode = code,
            CarrierName = name,
            IsActive = request.IsActive
        };
        await _shipmentRepository.AddCarrierAsync(carrier, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new CarrierDto
        {
            CarrierId = carrier.CarrierId,
            CarrierCode = carrier.CarrierCode,
            CarrierName = carrier.CarrierName,
            IsActive = carrier.IsActive
        };
    }

    public async Task<CarrierDto> UpdateCarrierAsync(int carrierId, UpsertCarrierRequestDto request, CancellationToken cancellationToken = default)
    {
        var code = request.CarrierCode?.Trim().ToUpperInvariant() ?? string.Empty;
        var name = request.CarrierName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(name))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "MÃ£ vÃ  tÃªn Ä‘Æ¡n vá»‹ váº­n chuyá»ƒn khÃ´ng Ä‘Æ°á»£c Ä‘á»ƒ trá»‘ng.", 400);
        }

        var carrier = await _shipmentRepository.GetCarrierByIdForUpdateAsync(carrierId, cancellationToken)
            ?? throw new NotFoundException("Carrier", carrierId);

        if (await _shipmentRepository.CarrierCodeExistsAsync(code, carrierId, cancellationToken))
        {
            throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"MÃ£ Ä‘Æ¡n vá»‹ váº­n chuyá»ƒn '{code}' Ä‘Ã£ tá»“n táº¡i.", 409);
        }

        carrier.CarrierCode = code;
        carrier.CarrierName = name;
        carrier.IsActive = request.IsActive;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new CarrierDto
        {
            CarrierId = carrier.CarrierId,
            CarrierCode = carrier.CarrierCode,
            CarrierName = carrier.CarrierName,
            IsActive = carrier.IsActive
        };
    }

    public async Task<CarrierDto> UpdateCarrierStatusAsync(int carrierId, UpdateCarrierStatusRequestDto request, CancellationToken cancellationToken = default)
    {
        var carrier = await _shipmentRepository.GetCarrierByIdForUpdateAsync(carrierId, cancellationToken)
            ?? throw new NotFoundException("Carrier", carrierId);

        carrier.IsActive = request.IsActive;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new CarrierDto
        {
            CarrierId = carrier.CarrierId,
            CarrierCode = carrier.CarrierCode,
            CarrierName = carrier.CarrierName,
            IsActive = carrier.IsActive
        };
    }

    public async Task<PagedResult<ShipmentDto>> GetShipmentsAsync(
        ShipmentQueryDto query,
        CancellationToken cancellationToken = default)
    {
        await _queryValidator.ValidateAndThrowAsync(query, cancellationToken);
        return await _shipmentRepository.GetPagedAsync(query, cancellationToken);
    }

    public async Task<ShipmentDto> CreateShipmentAsync(
        long sellerOrderId,
        CreateShipmentRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _createValidator.ValidateAndThrowAsync(request, cancellationToken);
        RequireCurrentUserId();

        var sellerOrder = await _shipmentRepository.GetSellerOrderForShipmentAsync(sellerOrderId, cancellationToken)
            ?? throw new NotFoundException("SellerOrder", sellerOrderId);

        if (sellerOrder.Status != SellerOrderStatuses.ReadyToShip &&
            sellerOrder.Status != SellerOrderStatuses.Shipped)
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"Chá»‰ cÃ³ thá»ƒ táº¡o váº­n Ä‘Æ¡n khi Ä‘Æ¡n con á»Ÿ tráº¡ng thÃ¡i ReadyToShip hoáº·c Shipped (hiá»‡n táº¡i: '{sellerOrder.Status}').",
                409);
        }

        var carrier = await _shipmentRepository.GetCarrierByIdAsync(request.CarrierId, cancellationToken)
            ?? throw new NotFoundException("Carrier", request.CarrierId);

        if (!carrier.IsActive)
        {
            throw new BusinessException(
                ErrorCodes.BusinessRuleViolation,
                $"HÃ£ng váº­n chuyá»ƒn '{carrier.CarrierName}' hiá»‡n Ä‘ang ngá»«ng hoáº¡t Ä‘á»™ng.",
                409);
        }

        var trackingNumber = request.TrackingNumber.Trim();
        if (await _shipmentRepository.TrackingNumberExistsAsync(carrier.CarrierId, trackingNumber, cancellationToken))
        {
            throw new BusinessException(
                ErrorCodes.ConcurrencyConflict,
                $"MÃ£ váº­n Ä‘Æ¡n '{trackingNumber}' Ä‘Ã£ tá»“n táº¡i á»Ÿ hÃ£ng {carrier.CarrierName}.",
                409);
        }

        var userId = RequireCurrentUserId();
        var now = DateTime.UtcNow;
        var isCod = sellerOrder.Order.Payments.Any(p => p.PaymentMethod == PaymentMethods.COD);
        var shippedAt = sellerOrder.Status == SellerOrderStatuses.Shipped ? now : (DateTime?)null;
        var etaBaseTime = shippedAt ?? now;
        var estimatedDeliveryAt = _trackingPositionService.CalculateEstimatedDeliveryAt(
            etaBaseTime,
            sellerOrder.Warehouse?.Latitude,
            sellerOrder.Warehouse?.Longitude,
            sellerOrder.Order.ShippingLatitude,
            sellerOrder.Order.ShippingLongitude);

        var shipment = new Shipment
        {
            SellerOrderId = sellerOrder.SellerOrderId,
            CarrierId = carrier.CarrierId,
            TrackingNumber = trackingNumber,
            ShippingStatus = ShippingStatuses.Preparing,
            CodAmount = request.CodAmount ?? (isCod ? sellerOrder.Subtotal : 0m),
            ShippedAt = shippedAt,
            EstimatedDeliveryAt = estimatedDeliveryAt,
            CreatedAt = now,
            TrackingEvents = new List<ShipmentTrackingEvent>
            {
                new()
                {
                    Milestone = "Preparing",
                    Title = "ÄÆ¡n hÃ ng Ä‘Ã£ Ä‘Æ°á»£c táº¡o váº­n Ä‘Æ¡n vÃ  Ä‘ang chuáº©n bá»‹ bÃ n giao",
                    Description = $"ÄVVC: {carrier.CarrierName} Â· MÃ£ váº­n Ä‘Æ¡n: {trackingNumber}",
                    LocationName = sellerOrder.Warehouse?.WarehouseName,
                    Latitude = sellerOrder.Warehouse?.Latitude,
                    Longitude = sellerOrder.Warehouse?.Longitude,
                    EventTime = now,
                    CreatedByUserId = userId
                }
            }
        };

        await _shipmentRepository.AddShipmentAsync(shipment, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return await _shipmentRepository.GetDtoByIdAsync(shipment.ShipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipment.ShipmentId);
    }

    public async Task<ShipmentDto> UpdateShipmentStatusAsync(
        long shipmentId,
        UpdateShipmentStatusRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _updateStatusValidator.ValidateAndThrowAsync(request, cancellationToken);
        var userId = RequireCurrentUserId();

        var shipment = await _shipmentRepository.GetByIdWithOrderAsync(shipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipmentId);

        var current = shipment.ShippingStatus;
        var next = request.Status;

        var isValidTransition = (current, next) switch
        {
            (ShippingStatuses.Preparing, ShippingStatuses.PickedUp) => true,
            (ShippingStatuses.PickedUp, ShippingStatuses.InTransit) => true,
            (ShippingStatuses.PickedUp, ShippingStatuses.Delivered) => true,
            (ShippingStatuses.PickedUp, ShippingStatuses.Failed) => true,
            (ShippingStatuses.InTransit, ShippingStatuses.Delivered) => true,
            (ShippingStatuses.InTransit, ShippingStatuses.Failed) => true,
            (ShippingStatuses.Failed, ShippingStatuses.Returned) => true,
            _ => false
        };

        if (!isValidTransition)
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"KhÃ´ng thá»ƒ chuyá»ƒn tráº¡ng thÃ¡i váº­n Ä‘Æ¡n tá»« '{current}' sang '{next}'.",
                409);
        }

        var now = DateTime.UtcNow;
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            shipment.ShippingStatus = next;
            shipment.UpdatedAt = now;

            if (next == ShippingStatuses.PickedUp)
            {
                shipment.ShippedAt = now;
                shipment.EstimatedDeliveryAt ??= _trackingPositionService.CalculateEstimatedDeliveryAt(
                    now,
                    shipment.SellerOrder.Warehouse?.Latitude,
                    shipment.SellerOrder.Warehouse?.Longitude,
                    shipment.SellerOrder.Order?.ShippingLatitude,
                    shipment.SellerOrder.Order?.ShippingLongitude);
                await _trackingEventWriter.WriteShipmentEventAsync(
                    shipment.ShipmentId,
                    "PickedUp",
                    "ÄÆ¡n vá»‹ váº­n chuyá»ƒn Ä‘Ã£ láº¥y hÃ ng thÃ nh cÃ´ng",
                    $"BÆ°u tÃ¡ {shipment.Carrier?.CarrierName ?? "Ä‘á»‘i tÃ¡c"} Ä‘Ã£ nháº­n kiá»‡n hÃ ng {shipment.TrackingNumber}",
                    createdByUserId: userId,
                    eventTime: now,
                    cancellationToken: ct);
                if (_notificationService != null)
                {
                    await _notificationService.CreateForUserAsync(
                        shipment.SellerOrder.Order.CustomerId,
                        NotificationTypes.OrderShipped,
                        $"Đơn {shipment.SellerOrder.Order.OrderCode} đã bàn giao vận chuyển",
                        $"Đơn vị vận chuyển đã lấy kiện hàng {shipment.TrackingNumber}.",
                        $"/orders/{shipment.SellerOrder.OrderId}",
                        sendCustomerEmailIfImportant: true,
                        ct);
                }
            }
            else if (next == ShippingStatuses.InTransit)
            {
                await _trackingEventWriter.WriteShipmentEventAsync(
                    shipment.ShipmentId,
                    "OutForDelivery",
                    "ÄÆ¡n hÃ ng Ä‘ang trÃªn Ä‘Æ°á»ng giao tá»›i báº¡n",
                    $"Kiá»‡n hÃ ng {shipment.TrackingNumber} Ä‘ang Ä‘Æ°á»£c váº­n chuyá»ƒn",
                    createdByUserId: userId,
                    eventTime: now,
                    cancellationToken: ct);
                if (_notificationService != null)
                {
                    await _notificationService.CreateForUserAsync(
                        shipment.SellerOrder.Order.CustomerId,
                        NotificationTypes.OrderInTransit,
                        $"Đơn {shipment.SellerOrder.Order.OrderCode} đang trên đường giao",
                        $"Kiện hàng {shipment.TrackingNumber} đang được vận chuyển tới bạn.",
                        $"/orders/{shipment.SellerOrder.OrderId}",
                        cancellationToken: ct);
                }
            }
            else if (next == ShippingStatuses.Delivered)
            {
                shipment.DeliveredAt = now;
                await _trackingEventWriter.WriteShipmentEventAsync(
                    shipment.ShipmentId,
                    "Delivered",
                    "Giao hÃ ng thÃ nh cÃ´ng",
                    $"Kiá»‡n hÃ ng {shipment.TrackingNumber} Ä‘Ã£ giao tá»›i ngÆ°á»i nháº­n",
                    createdByUserId: userId,
                    eventTime: now,
                    cancellationToken: ct);
                var prevSo = shipment.SellerOrder.Status;
                shipment.SellerOrder.Status = SellerOrderStatuses.Delivered;
                shipment.SellerOrder.UpdatedAt = now;

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    shipment.SellerOrder.OrderId,
                    shipment.SellerOrder.SellerOrderId,
                    prevSo,
                    SellerOrderStatuses.Delivered,
                    $"Giao hÃ ng thÃ nh cÃ´ng ({shipment.TrackingNumber})",
                    userId,
                    now,
                    ct);

                var nextOrderStatus = OrderStatusCalculator.ComputeAggregateOrderStatus(shipment.SellerOrder.Order);
                if (nextOrderStatus != shipment.SellerOrder.Order.OrderStatus)
                {
                    var prevOrder = shipment.SellerOrder.Order.OrderStatus;
                    shipment.SellerOrder.Order.OrderStatus = nextOrderStatus;
                    shipment.SellerOrder.Order.UpdatedAt = now;

                    await _trackingEventWriter.WriteOrderStatusEventAsync(
                        shipment.SellerOrder.OrderId,
                        null,
                        prevOrder,
                        nextOrderStatus,
                        "Äá»“ng bá»™ khi váº­n Ä‘Æ¡n giao thÃ nh cÃ´ng",
                        userId,
                        now,
                        ct);
                }
            }
            else if (next == ShippingStatuses.Failed)
            {
                shipment.DeliveryAttempts += 1;
                shipment.FailedReason = request.FailedReason?.Trim();
                await _trackingEventWriter.WriteShipmentEventAsync(
                    shipment.ShipmentId,
                    "Failed",
                    "Giao hÃ ng khÃ´ng thÃ nh cÃ´ng",
                    shipment.FailedReason ?? "KhÃ´ng liÃªn há»‡ Ä‘Æ°á»£c ngÆ°á»i nháº­n",
                    createdByUserId: userId,
                    eventTime: now,
                    cancellationToken: ct);
                var prevSo = shipment.SellerOrder.Status;
                shipment.SellerOrder.Status = SellerOrderStatuses.DeliveryFailed;
                shipment.SellerOrder.UpdatedAt = now;

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    shipment.SellerOrder.OrderId,
                    shipment.SellerOrder.SellerOrderId,
                    prevSo,
                    SellerOrderStatuses.DeliveryFailed,
                    shipment.FailedReason ?? "Giao hÃ ng tháº¥t báº¡i",
                    userId,
                    now,
                    ct);
            }
            else if (next == ShippingStatuses.Returned)
            {
                await _trackingEventWriter.WriteShipmentEventAsync(
                    shipment.ShipmentId,
                    "Returned",
                    "ÄÆ¡n hÃ ng Ä‘ang Ä‘Æ°á»£c hoÃ n vá» kho",
                    $"Kiá»‡n hÃ ng {shipment.TrackingNumber} Ä‘Ã£ hoÃ n vá» kho xá»­ lÃ½",
                    createdByUserId: userId,
                    eventTime: now,
                    cancellationToken: ct);
                if (shipment.SellerOrder.WarehouseId.HasValue && shipment.SellerOrder.Items.Count > 0)
                {
                    var returnLocationId = await _shipmentRepository.GetReturnLocationIdAsync(
                        shipment.SellerOrder.WarehouseId.Value, ct);
                    if (returnLocationId.HasValue)
                    {
                        var receipt = new Domain.Entities.Warehouse.InventoryReceipt
                        {
                            WarehouseId = shipment.SellerOrder.WarehouseId.Value,
                            ReceiptCode = $"PNK-RET-{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                            ReceiptType = ReceiptTypes.CustomerReturn,
                            Status = ReceiptStatuses.Draft,
                            SenderSellerId = shipment.SellerOrder.SellerId,
                            CreatedBy = userId,
                            CreatedAt = now,
                            Note = $"Nháº­p hoÃ n tá»« váº­n Ä‘Æ¡n {shipment.TrackingNumber} giao tháº¥t báº¡i",
                            Details = shipment.SellerOrder.Items.Select(item => new Domain.Entities.Warehouse.ReceiptDetail
                            {
                                WarehouseId = shipment.SellerOrder.WarehouseId.Value,
                                LocationId = returnLocationId.Value,
                                VariantId = item.VariantId,
                                Quantity = item.Quantity
                            }).ToList()
                        };
                        await _shipmentRepository.AddReturnReceiptAsync(receipt, ct);
                    }
                }

                var prevSo = shipment.SellerOrder.Status;
                shipment.SellerOrder.Status = SellerOrderStatuses.Returned;
                shipment.SellerOrder.UpdatedAt = now;

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    shipment.SellerOrder.OrderId,
                    shipment.SellerOrder.SellerOrderId,
                    prevSo,
                    SellerOrderStatuses.Returned,
                    $"HÃ ng hoÃ n ({shipment.TrackingNumber}) Ä‘Ã£ vá» kho chá» kiá»ƒm tra nháº­p kho",
                    userId,
                    now,
                    ct);

                var nextOrderStatus = OrderStatusCalculator.ComputeAggregateOrderStatus(shipment.SellerOrder.Order);
                if (nextOrderStatus != shipment.SellerOrder.Order.OrderStatus)
                {
                    var prevOrder = shipment.SellerOrder.Order.OrderStatus;
                    shipment.SellerOrder.Order.OrderStatus = nextOrderStatus;
                    shipment.SellerOrder.Order.UpdatedAt = now;

                    await _trackingEventWriter.WriteOrderStatusEventAsync(
                        shipment.SellerOrder.OrderId,
                        null,
                        prevOrder,
                        nextOrderStatus,
                        "Äá»“ng bá»™ khi váº­n Ä‘Æ¡n hoÃ n vá» kho",
                        userId,
                        now,
                        ct);
                }
            }

            if (_notificationService != null)
            {
                await _notificationService.CreateForRolesAsync(
                    [RoleNames.WarehouseStaff, RoleNames.WarehouseManager],
                    NotificationTypes.WarehouseReturnToInspect,
                    $"Hàng hoàn {shipment.TrackingNumber} cần kiểm tra",
                    $"Vận đơn {shipment.TrackingNumber} đã hoàn về kho, vui lòng kiểm tra phiếu nhập hoàn.",
                    "/warehouse/returns",
                    ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _shipmentRepository.GetDtoByIdAsync(shipment.ShipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipment.ShipmentId);
    }

    public async Task<ShipmentDto> FailShipmentAsync(
        long shipmentId,
        FailShipmentRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var reason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new BusinessException(
                ErrorCodes.ValidationError,
                "Vui lÃ²ng nháº­p lÃ½ do giao hÃ ng tháº¥t báº¡i.",
                400);
        }

        var shipment = await _shipmentRepository.GetByIdWithOrderAsync(shipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipmentId);

        if (shipment.ShippingStatus != ShippingStatuses.PickedUp &&
            shipment.ShippingStatus != ShippingStatuses.InTransit)
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"Chá»‰ cÃ³ thá»ƒ Ä‘Ã¡nh dáº¥u giao tháº¥t báº¡i khi váº­n Ä‘Æ¡n Ä‘ang á»Ÿ tráº¡ng thÃ¡i PickedUp hoáº·c InTransit (hiá»‡n táº¡i: '{shipment.ShippingStatus}').",
                409);
        }

        var now = DateTime.UtcNow;
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            shipment.DeliveryAttempts += 1;
            shipment.ShippingStatus = ShippingStatuses.Failed;
            shipment.FailedReason = reason;
            shipment.UpdatedAt = now;

            await _trackingEventWriter.WriteShipmentEventAsync(
                shipment.ShipmentId,
                "Failed",
                $"Giao hÃ ng khÃ´ng thÃ nh cÃ´ng (Láº§n {shipment.DeliveryAttempts})",
                reason,
                createdByUserId: userId,
                eventTime: now,
                cancellationToken: ct);

            var prevSo = shipment.SellerOrder.Status;
            shipment.SellerOrder.Status = SellerOrderStatuses.DeliveryFailed;
            shipment.SellerOrder.UpdatedAt = now;

            await _trackingEventWriter.WriteOrderStatusEventAsync(
                shipment.SellerOrder.OrderId,
                shipment.SellerOrder.SellerOrderId,
                prevSo,
                SellerOrderStatuses.DeliveryFailed,
                reason,
                userId,
                now,
                ct);

            if (_notificationService != null)
            {
                await _notificationService.CreateForUserAsync(
                    shipment.SellerOrder.Order.CustomerId,
                    NotificationTypes.OrderDeliveryFailed,
                    $"Giao hàng không thành công - {shipment.SellerOrder.Order.OrderCode}",
                    $"Vận đơn {shipment.TrackingNumber} giao thất bại (lần {shipment.DeliveryAttempts}): {reason}",
                    $"/orders/{shipment.SellerOrder.OrderId}",
                    sendCustomerEmailIfImportant: true,
                    ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _shipmentRepository.GetDtoByIdAsync(shipment.ShipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipment.ShipmentId);
    }

    public async Task<ShipmentDto> RedeliverShipmentAsync(
        long shipmentId,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var shipment = await _shipmentRepository.GetByIdWithOrderAsync(shipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipmentId);

        if (shipment.ShippingStatus != ShippingStatuses.Failed)
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"Chá»‰ cÃ³ thá»ƒ giao láº¡i khi váº­n Ä‘Æ¡n Ä‘ang á»Ÿ tráº¡ng thÃ¡i Failed (hiá»‡n táº¡i: '{shipment.ShippingStatus}').",
                409);
        }

        var maxAttempts = int.TryParse(_configuration?["Tracking:MaxDeliveryAttempts"], out var parsedMax) && parsedMax > 0
            ? parsedMax
            : 3;

        if (shipment.DeliveryAttempts >= maxAttempts)
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"Váº­n Ä‘Æ¡n Ä‘Ã£ giao tháº¥t báº¡i {shipment.DeliveryAttempts}/{maxAttempts} láº§n, vui lÃ²ng chuyá»ƒn sang hoÃ n hÃ ng (/return).",
                409);
        }

        var now = DateTime.UtcNow;
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            shipment.ShippingStatus = ShippingStatuses.InTransit;
            shipment.UpdatedAt = now;

            await _trackingEventWriter.WriteShipmentEventAsync(
                shipment.ShipmentId,
                "OutForDelivery",
                $"Äang giao láº¡i (Láº§n {shipment.DeliveryAttempts + 1})",
                $"BÆ°u tÃ¡ Ä‘ang giao láº¡i kiá»‡n hÃ ng {shipment.TrackingNumber}",
                createdByUserId: userId,
                eventTime: now,
                cancellationToken: ct);

            var prevSo = shipment.SellerOrder.Status;
            shipment.SellerOrder.Status = SellerOrderStatuses.Shipped;
            shipment.SellerOrder.UpdatedAt = now;

            await _trackingEventWriter.WriteOrderStatusEventAsync(
                shipment.SellerOrder.OrderId,
                shipment.SellerOrder.SellerOrderId,
                prevSo,
                SellerOrderStatuses.Shipped,
                $"Äang giao láº¡i váº­n Ä‘Æ¡n {shipment.TrackingNumber} (láº§n {shipment.DeliveryAttempts + 1})",
                userId,
                now,
                ct);

            if (_notificationService != null)
            {
                await _notificationService.CreateForUserAsync(
                    shipment.SellerOrder.Order.CustomerId,
                    NotificationTypes.OrderInTransit,
                    $"Đơn {shipment.SellerOrder.Order.OrderCode} đang được giao lại",
                    $"Bưu tá đang giao lại kiện hàng {shipment.TrackingNumber} (lần {shipment.DeliveryAttempts + 1}).",
                    $"/orders/{shipment.SellerOrder.OrderId}",
                    cancellationToken: ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _shipmentRepository.GetDtoByIdAsync(shipment.ShipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipment.ShipmentId);
    }

    public async Task<ShipmentDto> ReturnShipmentAsync(
        long shipmentId,
        ReturnShipmentRequestDto? request = null,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var shipment = await _shipmentRepository.GetByIdWithOrderAsync(shipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipmentId);

        if (shipment.ShippingStatus != ShippingStatuses.Failed &&
            shipment.ShippingStatus != ShippingStatuses.InTransit)
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"Chá»‰ cÃ³ thá»ƒ hoÃ n hÃ ng khi váº­n Ä‘Æ¡n Ä‘ang á»Ÿ tráº¡ng thÃ¡i Failed hoáº·c InTransit (hiá»‡n táº¡i: '{shipment.ShippingStatus}').",
                409);
        }

        var reason = string.IsNullOrWhiteSpace(request?.Reason)
            ? $"HoÃ n hÃ ng tá»« váº­n Ä‘Æ¡n {shipment.TrackingNumber}"
            : request.Reason.Trim();

        var now = DateTime.UtcNow;
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            shipment.ShippingStatus = ShippingStatuses.Returned;
            shipment.UpdatedAt = now;

            await _trackingEventWriter.WriteShipmentEventAsync(
                shipment.ShipmentId,
                "Returned",
                "ÄÆ¡n hÃ ng Ä‘ang Ä‘Æ°á»£c hoÃ n vá» kho",
                reason,
                createdByUserId: userId,
                eventTime: now,
                cancellationToken: ct);

            if (shipment.SellerOrder.WarehouseId.HasValue && shipment.SellerOrder.Items.Count > 0)
            {
                var returnLocationId = await _shipmentRepository.GetReturnLocationIdAsync(
                    shipment.SellerOrder.WarehouseId.Value, ct);
                if (returnLocationId.HasValue)
                {
                    var receipt = new Domain.Entities.Warehouse.InventoryReceipt
                    {
                        WarehouseId = shipment.SellerOrder.WarehouseId.Value,
                        ReceiptCode = $"PNK-RET-{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                        ReceiptType = ReceiptTypes.CustomerReturn,
                        Status = ReceiptStatuses.Draft,
                        SenderSellerId = shipment.SellerOrder.SellerId,
                        CreatedBy = userId,
                        CreatedAt = now,
                        Note = reason,
                        Details = shipment.SellerOrder.Items.Select(item => new Domain.Entities.Warehouse.ReceiptDetail
                        {
                            WarehouseId = shipment.SellerOrder.WarehouseId.Value,
                            LocationId = returnLocationId.Value,
                            VariantId = item.VariantId,
                            Quantity = item.Quantity
                        }).ToList()
                    };
                    await _shipmentRepository.AddReturnReceiptAsync(receipt, ct);
                }
            }

            var prevSo = shipment.SellerOrder.Status;
            shipment.SellerOrder.Status = SellerOrderStatuses.Returned;
            shipment.SellerOrder.UpdatedAt = now;

            await _trackingEventWriter.WriteOrderStatusEventAsync(
                shipment.SellerOrder.OrderId,
                shipment.SellerOrder.SellerOrderId,
                prevSo,
                SellerOrderStatuses.Returned,
                reason,
                userId,
                now,
                ct);

            var nextOrderStatus = OrderStatusCalculator.ComputeAggregateOrderStatus(shipment.SellerOrder.Order);
            if (nextOrderStatus != shipment.SellerOrder.Order.OrderStatus)
            {
                var prevOrder = shipment.SellerOrder.Order.OrderStatus;
                shipment.SellerOrder.Order.OrderStatus = nextOrderStatus;
                shipment.SellerOrder.Order.UpdatedAt = now;

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    shipment.SellerOrder.OrderId,
                    null,
                    prevOrder,
                    nextOrderStatus,
                    "Äá»“ng bá»™ khi váº­n Ä‘Æ¡n hoÃ n vá» kho",
                    userId,
                    now,
                    ct);
            }

            if (_notificationService != null)
            {
                await _notificationService.CreateForRolesAsync(
                    [RoleNames.WarehouseStaff, RoleNames.WarehouseManager],
                    NotificationTypes.WarehouseReturnToInspect,
                    $"Hàng hoàn {shipment.TrackingNumber} cần kiểm tra",
                    $"Vận đơn {shipment.TrackingNumber} đã hoàn về kho, vui lòng kiểm tra phiếu nhập hoàn.",
                    "/warehouse/returns",
                    ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _shipmentRepository.GetDtoByIdAsync(shipment.ShipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipment.ShipmentId);
    }

    public async Task<ShipmentDto> AddTrackingEventAsync(
        long shipmentId,
        CreateShipmentTrackingEventRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var title = request.Title?.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "TiÃªu Ä‘á» cháº·ng váº­n chuyá»ƒn khÃ´ng Ä‘Æ°á»£c Ä‘á»ƒ trá»‘ng.", 400);
        }

        if (request.Latitude.HasValue && (request.Latitude.Value < -90m || request.Latitude.Value > 90m))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "VÄ© Ä‘á»™ (Latitude) pháº£i náº±m trong khoáº£ng tá»« -90 Ä‘áº¿n 90.", 400);
        }

        if (request.Longitude.HasValue && (request.Longitude.Value < -180m || request.Longitude.Value > 180m))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Kinh Ä‘á»™ (Longitude) pháº£i náº±m trong khoáº£ng tá»« -180 Ä‘áº¿n 180.", 400);
        }

        var shipment = await _shipmentRepository.GetByIdWithOrderAsync(shipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipmentId);

        if (shipment.ShippingStatus is ShippingStatuses.Delivered or ShippingStatuses.Returned)
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"KhÃ´ng thá»ƒ thÃªm cháº·ng hÃ nh trÃ¬nh khi váº­n Ä‘Æ¡n Ä‘Ã£ á»Ÿ tráº¡ng thÃ¡i '{shipment.ShippingStatus}'.",
                409);
        }

        var milestone = string.IsNullOrWhiteSpace(request.Milestone) ? "InTransit" : request.Milestone.Trim();
        var latestEvent = shipment.TrackingEvents.OrderByDescending(e => e.EventTime).FirstOrDefault();
        var eventTime = request.EventTime ?? DateTime.UtcNow;

        if (latestEvent != null && eventTime < latestEvent.EventTime)
        {
            throw new BusinessException(
                ErrorCodes.ValidationError,
                "Thá»i gian sá»± kiá»‡n má»›i khÃ´ng Ä‘Æ°á»£c nhá» hÆ¡n sá»± kiá»‡n trÆ°á»›c Ä‘Ã³.",
                400);
        }

        var currentMilestone = latestEvent?.Milestone ?? shipment.ShippingStatus;
        if (!IsValidMilestoneTransition(currentMilestone, milestone))
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"KhÃ´ng thá»ƒ chuyá»ƒn cháº·ng hÃ nh trÃ¬nh tá»« '{currentMilestone}' sang '{milestone}'.",
                409);
        }

        var trackingEvent = new ShipmentTrackingEvent
        {
            ShipmentId = shipment.ShipmentId,
            Milestone = milestone,
            Title = title,
            Description = request.Description?.Trim(),
            LocationName = request.LocationName?.Trim(),
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            EventTime = eventTime,
            CreatedByUserId = userId
        };

        await _shipmentRepository.AddTrackingEventAsync(trackingEvent, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return await _shipmentRepository.GetDtoByIdAsync(shipment.ShipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipment.ShipmentId);
    }

    private static bool IsValidMilestoneTransition(string current, string next)
    {
        return (current, next) switch
        {
            ("Preparing", "PickedUp") => true,
            ("PickedUp", "ArrivedHub" or "LeftHub" or "InTransit" or "OutForDelivery" or "Failed") => true,
            ("ArrivedHub", "LeftHub" or "InTransit" or "OutForDelivery" or "Failed") => true,
            ("LeftHub", "ArrivedHub" or "InTransit" or "OutForDelivery" or "Failed") => true,
            ("InTransit", "ArrivedHub" or "LeftHub" or "InTransit" or "OutForDelivery" or "Delivered" or "Failed") => true,
            ("OutForDelivery", "Delivered" or "Failed") => true,
            ("Failed", "OutForDelivery" or "InTransit" or "Returned") => true,
            _ => false
        };
    }

    public async Task<ShipmentDto> TrackByNumberForCustomerAsync(
        string trackingNumber,
        CancellationToken cancellationToken = default)
    {
        var customerId = RequireCurrentUserId();
        var trimmed = trackingNumber?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "MÃ£ váº­n Ä‘Æ¡n khÃ´ng Ä‘Æ°á»£c Ä‘á»ƒ trá»‘ng.", 400);
        }

        return await _shipmentRepository.GetByTrackingForCustomerAsync(customerId, trimmed, cancellationToken)
            ?? throw new NotFoundException("Shipment", trimmed);
    }

    private long RequireCurrentUserId()
    {
        return _currentUser.UserId ?? throw BusinessException.Unauthorized();
    }
}
