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
    private readonly IRefundRepository? _refundRepository;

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
        INotificationService? notificationService = null,
        IRefundRepository? refundRepository = null)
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
        _refundRepository = refundRepository;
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
            throw new BusinessException(ErrorCodes.ValidationError, "Mã và tên đơn vị vận chuyển không được để trống.", 400);
        }

        if (await _shipmentRepository.CarrierCodeExistsAsync(code, null, cancellationToken))
        {
            throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Mã đơn vị vận chuyển '{code}' đã tồn tại.", 409);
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
            throw new BusinessException(ErrorCodes.ValidationError, "Mã và tên đơn vị vận chuyển không được để trống.", 400);
        }

        var carrier = await _shipmentRepository.GetCarrierByIdForUpdateAsync(carrierId, cancellationToken)
            ?? throw new NotFoundException("Carrier", carrierId);

        if (await _shipmentRepository.CarrierCodeExistsAsync(code, carrierId, cancellationToken))
        {
            throw new BusinessException(ErrorCodes.BusinessRuleViolation, $"Mã đơn vị vận chuyển '{code}' đã tồn tại.", 409);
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
        var userId = RequireCurrentUserId();
        var now = DateTime.UtcNow;
        var trackingNumber = request.TrackingNumber.Trim();
        long createdShipmentId = 0;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var sellerOrder = await _shipmentRepository.GetSellerOrderForShipmentAsync(sellerOrderId, ct)
                ?? throw new NotFoundException("SellerOrder", sellerOrderId);

            if (sellerOrder.Status != SellerOrderStatuses.ReadyToShip &&
                sellerOrder.Status != SellerOrderStatuses.Shipped)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể tạo vận đơn khi đơn con ở trạng thái ReadyToShip hoặc Shipped (hiện tại: '{sellerOrder.Status}').",
                    409);
            }

            if (sellerOrder.Shipments.Any(s =>
                s.ShippingStatus != ShippingStatuses.Failed &&
                s.ShippingStatus != ShippingStatuses.Returned))
            {
                throw new BusinessException(
                    ErrorCodes.BusinessRuleViolation,
                    $"Đơn con #{sellerOrder.SellerOrderId} đã có vận đơn đang hoạt động, không thể tạo trùng vận đơn mới.",
                    409);
            }

            var carrier = await _shipmentRepository.GetCarrierByIdAsync(request.CarrierId, ct)
                ?? throw new NotFoundException("Carrier", request.CarrierId);

            if (!carrier.IsActive)
            {
                throw new BusinessException(
                    ErrorCodes.BusinessRuleViolation,
                    $"Hãng vận chuyển '{carrier.CarrierName}' hiện đang ngừng hoạt động.",
                    409);
            }

            if (await _shipmentRepository.TrackingNumberExistsAsync(carrier.CarrierId, trackingNumber, ct))
            {
                throw new BusinessException(
                    ErrorCodes.ConcurrencyConflict,
                    $"Mã vận đơn '{trackingNumber}' đã tồn tại ở hãng {carrier.CarrierName}.",
                    409);
            }

            var isCod = sellerOrder.Order.Payments.Any(p => p.PaymentMethod == PaymentMethods.COD);
            decimal defaultCodAmount = 0m;
            if (isCod)
            {
                var order = sellerOrder.Order;
                if (order.TotalAmount > 0m)
                {
                    var activeSellerOrders = order.SellerOrders
                        .Where(s => s.Status != SellerOrderStatuses.Cancelled)
                        .ToList();

                    if (order.SellerOrders.Count <= 1 || activeSellerOrders.Count <= 1)
                    {
                        defaultCodAmount = order.TotalAmount;
                    }
                    else
                    {
                        var netItemAmount = OrderRefundCalculator.ComputeSellerOrderNetPaid(order, sellerOrder);
                        var activeSubtotalSum = activeSellerOrders.Sum(s => s.Subtotal);
                        var allocatedShip = activeSubtotalSum > 0m && order.ShippingFee > 0m
                            ? Math.Round(order.ShippingFee * (sellerOrder.Subtotal / activeSubtotalSum), 2, MidpointRounding.AwayFromZero)
                            : 0m;
                        defaultCodAmount = Math.Max(0m, netItemAmount + allocatedShip);
                    }
                }
                else
                {
                    defaultCodAmount = Math.Max(0m, sellerOrder.Subtotal - sellerOrder.ShopDiscountAmount);
                }
            }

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
                CodAmount = request.CodAmount ?? defaultCodAmount,
                ShippedAt = shippedAt,
                EstimatedDeliveryAt = estimatedDeliveryAt,
                CreatedAt = now,
                TrackingEvents = new List<ShipmentTrackingEvent>
                {
                    new()
                    {
                        Milestone = "Preparing",
                        Title = "Đơn hàng đã được tạo vận đơn và đang chuẩn bị bàn giao",
                        Description = $"ĐVVC: {carrier.CarrierName} · Mã vận đơn: {trackingNumber}",
                        LocationName = sellerOrder.Warehouse?.WarehouseName,
                        Latitude = sellerOrder.Warehouse?.Latitude,
                        Longitude = sellerOrder.Warehouse?.Longitude,
                        EventTime = now,
                        CreatedByUserId = userId
                    }
                }
            };

            await _shipmentRepository.AddShipmentAsync(shipment, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            createdShipmentId = shipment.ShipmentId;
        }, cancellationToken);

        return await _shipmentRepository.GetDtoByIdAsync(createdShipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", createdShipmentId);
    }

    public async Task<ShipmentDto> UpdateShipmentStatusAsync(
        long shipmentId,
        UpdateShipmentStatusRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _updateStatusValidator.ValidateAndThrowAsync(request, cancellationToken);
        var userId = RequireCurrentUserId();
        var next = request.Status;
        var now = DateTime.UtcNow;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var shipment = await _shipmentRepository.GetByIdWithOrderAsync(shipmentId, ct)
                ?? throw new NotFoundException("Shipment", shipmentId);

            var current = shipment.ShippingStatus;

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
                    $"Không thể chuyển trạng thái vận đơn từ '{current}' sang '{next}'.",
                    409);
            }

            // Chặn giao nhận vận đơn nếu đơn con đã bị hủy hoặc chưa xuất kho (Issue chưa Dispatched -> SellerOrder chưa Shipped)
            var sellerOrderStatus = shipment.SellerOrder.Status;
            if (sellerOrderStatus == SellerOrderStatuses.Cancelled ||
                sellerOrderStatus == SellerOrderStatuses.Pending ||
                sellerOrderStatus == SellerOrderStatuses.Confirmed ||
                sellerOrderStatus == SellerOrderStatuses.Preparing ||
                sellerOrderStatus == SellerOrderStatuses.ReadyToShip)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Không thể cập nhật vận đơn khi đơn con đang ở trạng thái '{sellerOrderStatus}' (phải hoàn tất xuất kho 'Shipped' trước khi bàn giao vận chuyển).",
                    409);
            }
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
                    "Đơn vị vận chuyển đã lấy hàng thành công",
                    $"Bưu tá {shipment.Carrier?.CarrierName ?? "đối tác"} đã nhận kiện hàng {shipment.TrackingNumber}",
                    createdByUserId: userId,
                    eventTime: now,
                    cancellationToken: ct);
                if (_notificationService != null && shipment.SellerOrder.Order != null)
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
                    "Đơn hàng đang trên đường giao tới bạn",
                    $"Kiện hàng {shipment.TrackingNumber} đang được vận chuyển",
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
                    "Giao hàng thành công",
                    $"Kiện hàng {shipment.TrackingNumber} đã giao tới người nhận",
                    createdByUserId: userId,
                    eventTime: now,
                    cancellationToken: ct);
                var prevSo = shipment.SellerOrder.Status;
                shipment.SellerOrder.Status = SellerOrderStatuses.Delivered;
                shipment.SellerOrder.UpdatedAt = now;

                if (shipment.SellerOrder.Order.Payments != null)
                {
                    var activeSellerOrders = shipment.SellerOrder.Order.SellerOrders
                        .Where(so => so.Status != SellerOrderStatuses.Cancelled && so.Status != SellerOrderStatuses.Returned)
                        .ToList();
                    var allActiveDelivered = activeSellerOrders.Count > 0 && activeSellerOrders.All(so =>
                        so.Status == SellerOrderStatuses.Delivered || so.Status == SellerOrderStatuses.Completed);

                    if (allActiveDelivered)
                    {
                        foreach (var codPayment in shipment.SellerOrder.Order.Payments
                            .Where(p => p.PaymentMethod == PaymentMethods.COD && p.PaymentStatus == PaymentStatuses.Pending))
                        {
                            codPayment.PaymentStatus = PaymentStatuses.Paid;
                            codPayment.PaidAt = now;
                            codPayment.UpdatedAt = now;
                        }
                    }
                }

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    shipment.SellerOrder.OrderId,
                    shipment.SellerOrder.SellerOrderId,
                    prevSo,
                    SellerOrderStatuses.Delivered,
                    $"Giao hàng thành công ({shipment.TrackingNumber})",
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
                        "Đồng bộ khi vận đơn giao thành công",
                        userId,
                        now,
                        ct);
                }

                if (_notificationService != null)
                {
                    await _notificationService.CreateForUserAsync(
                        shipment.SellerOrder.Order.CustomerId,
                        NotificationTypes.OrderDelivered,
                        $"Đơn {shipment.SellerOrder.Order.OrderCode} đã giao thành công",
                        $"Kiện hàng {shipment.TrackingNumber} đã giao tới bạn. Vui lòng kiểm tra và xác nhận đã nhận hàng.",
                        $"/orders/{shipment.SellerOrder.OrderId}",
                        sendCustomerEmailIfImportant: true,
                        ct);

                    if (shipment.SellerOrder.Seller != null)
                    {
                        await _notificationService.CreateForUserAsync(
                            shipment.SellerOrder.Seller.UserId,
                            NotificationTypes.SellerOrderCompleted,
                            $"Kiện hàng #{shipment.SellerOrder.SellerOrderId} đã giao thành công",
                            $"Vận đơn {shipment.TrackingNumber} (đơn {shipment.SellerOrder.Order.OrderCode}) đã giao tới khách hàng.",
                            $"/seller/orders/{shipment.SellerOrder.SellerOrderId}",
                            cancellationToken: ct);
                    }
                }
            }
            else if (next == ShippingStatuses.Failed)
            {
                shipment.DeliveryAttempts += 1;
                shipment.FailedReason = request.FailedReason?.Trim();
                await _trackingEventWriter.WriteShipmentEventAsync(
                    shipment.ShipmentId,
                    "Failed",
                    "Giao hàng không thành công",
                    shipment.FailedReason ?? "Không liên hệ được người nhận",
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
                    shipment.FailedReason ?? "Giao hàng thất bại",
                    userId,
                    now,
                    ct);

                if (_notificationService != null)
                {
                    await _notificationService.CreateForUserAsync(
                        shipment.SellerOrder.Order.CustomerId,
                        NotificationTypes.OrderDeliveryFailed,
                        $"Giao hàng không thành công - {shipment.SellerOrder.Order.OrderCode}",
                        $"Vận đơn {shipment.TrackingNumber} giao thất bại (lần {shipment.DeliveryAttempts}): {shipment.FailedReason ?? "Không liên hệ được người nhận"}",
                        $"/orders/{shipment.SellerOrder.OrderId}",
                        sendCustomerEmailIfImportant: true,
                        ct);
                }
            }
            else if (next == ShippingStatuses.Returned)
            {
                await _trackingEventWriter.WriteShipmentEventAsync(
                    shipment.ShipmentId,
                    "Returned",
                    "Đơn hàng đang được hoàn về kho",
                    $"Kiện hàng {shipment.TrackingNumber} đã hoàn về kho xử lý",
                    createdByUserId: userId,
                    eventTime: now,
                    cancellationToken: ct);
                if (shipment.SellerOrder.WarehouseId.HasValue && shipment.SellerOrder.Items.Count > 0)
                {
                    var returnLocationId = await _shipmentRepository.GetReturnLocationIdAsync(
                        shipment.SellerOrder.WarehouseId.Value, ct);
                    if (!returnLocationId.HasValue)
                    {
                        throw new BusinessException(
                            ErrorCodes.InvalidLocation,
                            $"Kho #{shipment.SellerOrder.WarehouseId.Value} chưa có vị trí khu hàng hoàn (Returns) đang hoạt động để lập phiếu nhập hoàn.",
                            409);
                    }

                    var receipt = new Domain.Entities.Warehouse.InventoryReceipt
                    {
                        WarehouseId = shipment.SellerOrder.WarehouseId.Value,
                        ReceiptCode = $"PNK-RET-{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                        ReceiptType = ReceiptTypes.CustomerReturn,
                        Status = ReceiptStatuses.Draft,
                        SenderSellerId = shipment.SellerOrder.SellerId,
                        CreatedBy = userId,
                        CreatedAt = now,
                        Note = $"Nhập hoàn từ vận đơn {shipment.TrackingNumber} giao thất bại",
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

                var prevSo = shipment.SellerOrder.Status;
                shipment.SellerOrder.Status = SellerOrderStatuses.Returned;
                shipment.SellerOrder.UpdatedAt = now;

                await TryCreateFailedDeliveryRefundAsync(
                    shipment,
                    $"Hoàn tiền do vận đơn {shipment.TrackingNumber} giao thất bại và hoàn về kho",
                    now,
                    ct);

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    shipment.SellerOrder.OrderId,
                    shipment.SellerOrder.SellerOrderId,
                    prevSo,
                    SellerOrderStatuses.Returned,
                    $"Hàng hoàn ({shipment.TrackingNumber}) đã về kho chờ kiểm tra nhập kho",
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
                        "Đồng bộ khi vận đơn hoàn về kho",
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
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _shipmentRepository.GetDtoByIdAsync(shipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipmentId);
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
                "Vui lòng nhập lý do giao hàng thất bại.",
                400);
        }

        var now = DateTime.UtcNow;
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var shipment = await _shipmentRepository.GetByIdWithOrderAsync(shipmentId, ct)
                ?? throw new NotFoundException("Shipment", shipmentId);

            if (shipment.ShippingStatus != ShippingStatuses.PickedUp &&
                shipment.ShippingStatus != ShippingStatuses.InTransit)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể đánh dấu giao thất bại khi vận đơn đang ở trạng thái PickedUp hoặc InTransit (hiện tại: '{shipment.ShippingStatus}').",
                    409);
            }

            shipment.DeliveryAttempts += 1;
            shipment.ShippingStatus = ShippingStatuses.Failed;
            shipment.FailedReason = reason;
            shipment.UpdatedAt = now;

            await _trackingEventWriter.WriteShipmentEventAsync(
                shipment.ShipmentId,
                "Failed",
                $"Giao hàng không thành công (Lần {shipment.DeliveryAttempts})",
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

        return await _shipmentRepository.GetDtoByIdAsync(shipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipmentId);
    }

    public async Task<ShipmentDto> RedeliverShipmentAsync(
        long shipmentId,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var maxAttempts = int.TryParse(_configuration?["Tracking:MaxDeliveryAttempts"], out var parsedMax) && parsedMax > 0
            ? parsedMax
            : 3;

        var now = DateTime.UtcNow;
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var shipment = await _shipmentRepository.GetByIdWithOrderAsync(shipmentId, ct)
                ?? throw new NotFoundException("Shipment", shipmentId);

            if (shipment.ShippingStatus != ShippingStatuses.Failed)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể giao lại khi vận đơn đang ở trạng thái Failed (hiện tại: '{shipment.ShippingStatus}').",
                    409);
            }

            if (shipment.DeliveryAttempts >= maxAttempts)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Vận đơn đã giao thất bại {shipment.DeliveryAttempts}/{maxAttempts} lần, vui lòng chuyển sang hoàn hàng (/return).",
                    409);
            }

            shipment.ShippingStatus = ShippingStatuses.InTransit;
            shipment.UpdatedAt = now;

            await _trackingEventWriter.WriteShipmentEventAsync(
                shipment.ShipmentId,
                "OutForDelivery",
                $"Đang giao lại (Lần {shipment.DeliveryAttempts + 1})",
                $"Bưu tá đang giao lại kiện hàng {shipment.TrackingNumber}",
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
                $"Đang giao lại vận đơn {shipment.TrackingNumber} (lần {shipment.DeliveryAttempts + 1})",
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

        return await _shipmentRepository.GetDtoByIdAsync(shipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipmentId);
    }

    public async Task<ShipmentDto> ReturnShipmentAsync(
        long shipmentId,
        ReturnShipmentRequestDto? request = null,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var now = DateTime.UtcNow;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var shipment = await _shipmentRepository.GetByIdWithOrderAsync(shipmentId, ct)
                ?? throw new NotFoundException("Shipment", shipmentId);

            if (shipment.ShippingStatus != ShippingStatuses.Failed &&
                shipment.ShippingStatus != ShippingStatuses.InTransit)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể hoàn hàng khi vận đơn đang ở trạng thái Failed hoặc InTransit (hiện tại: '{shipment.ShippingStatus}').",
                    409);
            }

            var reason = string.IsNullOrWhiteSpace(request?.Reason)
                ? $"Hoàn hàng từ vận đơn {shipment.TrackingNumber}"
                : request.Reason.Trim();

            shipment.ShippingStatus = ShippingStatuses.Returned;
            shipment.UpdatedAt = now;

            await _trackingEventWriter.WriteShipmentEventAsync(
                shipment.ShipmentId,
                "Returned",
                "Đơn hàng đang được hoàn về kho",
                reason,
                createdByUserId: userId,
                eventTime: now,
                cancellationToken: ct);

            if (shipment.SellerOrder.WarehouseId.HasValue && shipment.SellerOrder.Items.Count > 0)
            {
                var returnLocationId = await _shipmentRepository.GetReturnLocationIdAsync(
                    shipment.SellerOrder.WarehouseId.Value, ct);
                if (!returnLocationId.HasValue)
                {
                    throw new BusinessException(
                        ErrorCodes.InvalidLocation,
                        $"Kho #{shipment.SellerOrder.WarehouseId.Value} chưa có vị trí khu hàng hoàn (Returns) đang hoạt động để lập phiếu nhập hoàn.",
                        409);
                }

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

            var prevSo = shipment.SellerOrder.Status;
            shipment.SellerOrder.Status = SellerOrderStatuses.Returned;
            shipment.SellerOrder.UpdatedAt = now;

            await TryCreateFailedDeliveryRefundAsync(shipment, $"Hoàn tiền do vận đơn {shipment.TrackingNumber} hoàn về kho: {reason}", now, ct);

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
                    "Đồng bộ khi vận đơn hoàn về kho",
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

        return await _shipmentRepository.GetDtoByIdAsync(shipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipmentId);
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
            throw new BusinessException(ErrorCodes.ValidationError, "Tiêu đề chặng vận chuyển không được để trống.", 400);
        }

        if (request.Latitude.HasValue && (request.Latitude.Value < -90m || request.Latitude.Value > 90m))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Vĩ độ (Latitude) phải nằm trong khoảng từ -90 đến 90.", 400);
        }

        if (request.Longitude.HasValue && (request.Longitude.Value < -180m || request.Longitude.Value > 180m))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Kinh độ (Longitude) phải nằm trong khoảng từ -180 đến 180.", 400);
        }

        var shipment = await _shipmentRepository.GetByIdWithOrderAsync(shipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipmentId);

        if (shipment.ShippingStatus is ShippingStatuses.Delivered or ShippingStatuses.Returned)
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"Không thể thêm chặng hành trình khi vận đơn đã ở trạng thái '{shipment.ShippingStatus}'.",
                409);
        }

        var milestone = string.IsNullOrWhiteSpace(request.Milestone) ? "InTransit" : request.Milestone.Trim();
        var latestEvent = shipment.TrackingEvents.OrderByDescending(e => e.EventTime).FirstOrDefault();
        var eventTime = request.EventTime ?? DateTime.UtcNow;

        if (latestEvent != null && eventTime < latestEvent.EventTime)
        {
            throw new BusinessException(
                ErrorCodes.ValidationError,
                "Thời gian sự kiện mới không được nhỏ hơn sự kiện trước đó.",
                400);
        }

        var currentMilestone = latestEvent?.Milestone ?? shipment.ShippingStatus;
        if (!IsValidMilestoneTransition(currentMilestone, milestone))
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"Không thể chuyển chặng hành trình từ '{currentMilestone}' sang '{milestone}'.",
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

        return await _shipmentRepository.GetDtoByIdAsync(shipmentId, cancellationToken)
            ?? throw new NotFoundException("Shipment", shipmentId);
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
            throw new BusinessException(ErrorCodes.ValidationError, "Mã vận đơn không được để trống.", 400);
        }

        return await _shipmentRepository.GetByTrackingForCustomerAsync(customerId, trimmed, cancellationToken)
            ?? throw new NotFoundException("Shipment", trimmed);
    }

    private async Task TryCreateFailedDeliveryRefundAsync(
        Shipment shipment,
        string reason,
        DateTime now,
        CancellationToken ct)
    {
        if (_refundRepository == null || shipment.SellerOrder.Order?.Payments == null)
        {
            return;
        }

        var order = shipment.SellerOrder.Order;
        var paidPayment = order.Payments.FirstOrDefault(p =>
            p.PaymentMethod != PaymentMethods.COD &&
            (p.PaymentStatus == PaymentStatuses.Paid || p.PaymentStatus == PaymentStatuses.PartiallyRefunded));
        if (paidPayment == null)
        {
            return;
        }

        var lockedPayment = await _refundRepository.GetPaymentForUpdateAsync(paidPayment.PaymentId, ct)
            ?? paidPayment;
        var existingRefunds = await _refundRepository.GetTotalNonRejectedRefundsForPaymentAsync(lockedPayment.PaymentId, ct);
        var remainingRefundable = Math.Max(0m, lockedPayment.Amount - existingRefunds);
        var netSoAmount = OrderRefundCalculator.ComputeSellerOrderNetPaid(order, shipment.SellerOrder);
        var refundAmount = Math.Min(netSoAmount, remainingRefundable);
        if (refundAmount <= 0m)
        {
            return;
        }

        await _refundRepository.AddAsync(new Refund
        {
            PaymentId = lockedPayment.PaymentId,
            SellerOrderId = shipment.SellerOrder.SellerOrderId,
            Amount = refundAmount,
            Reason = reason.Length <= 500 ? reason : reason[..500],
            RefundStatus = RefundStatuses.Pending,
            CreatedAt = now
        }, ct);
    }

    private long RequireCurrentUserId()
    {
        return _currentUser.UserId ?? throw BusinessException.Unauthorized();
    }
}
