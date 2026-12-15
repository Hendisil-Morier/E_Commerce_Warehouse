using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;

namespace ECommerceWarehouse.Application.Services;

public class SellerOrderService : ISellerOrderService
{
    private readonly IOrderRepository _orderRepository;
    private readonly IRefundRepository _refundRepository;
    private readonly IInventoryIssueRepository _issueRepository;
    private readonly IInventoryLedgerService _inventoryLedgerService;
    private readonly IApprovedSellerResolver _approvedSellerResolver;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IValidator<SellerOrderQueryDto> _queryValidator;
    private readonly IValidator<CancelSellerOrderRequestDto> _cancelValidator;
    private readonly ITrackingEventWriter _trackingEventWriter;
    private readonly INotificationService? _notificationService;
    private readonly IPromotionService? _promotionService;

    public SellerOrderService(
        IOrderRepository orderRepository,
        IRefundRepository refundRepository,
        IInventoryIssueRepository issueRepository,
        IInventoryLedgerService inventoryLedgerService,
        IApprovedSellerResolver approvedSellerResolver,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IValidator<SellerOrderQueryDto> queryValidator,
        IValidator<CancelSellerOrderRequestDto> cancelValidator,
        ITrackingEventWriter? trackingEventWriter = null,
        INotificationService? notificationService = null,
        IPromotionService? promotionService = null)
    {
        _orderRepository = orderRepository;
        _refundRepository = refundRepository;
        _issueRepository = issueRepository;
        _inventoryLedgerService = inventoryLedgerService;
        _approvedSellerResolver = approvedSellerResolver;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _queryValidator = queryValidator;
        _cancelValidator = cancelValidator;
        _trackingEventWriter = trackingEventWriter ?? new TrackingEventWriter(orderRepository);
        _notificationService = notificationService;
        _promotionService = promotionService;
    }

    public async Task<PagedResult<SellerOrderListItemDto>> GetMySellerOrdersAsync(
        SellerOrderQueryDto query,
        CancellationToken cancellationToken = default)
    {
        await _queryValidator.ValidateAndThrowAsync(query, cancellationToken);
        var sellerId = await RequireSellerIdAsync(cancellationToken);
        return await _orderRepository.GetSellerOrdersPagedAsync(sellerId, query, cancellationToken);
    }

    public async Task<SellerOrderStatusCountsDto> GetMySellerOrderStatusCountsAsync(CancellationToken cancellationToken = default)
    {
        var sellerId = await RequireSellerIdAsync(cancellationToken);
        return await _orderRepository.GetSellerOrderStatusCountsAsync(sellerId, cancellationToken);
    }
    public async Task<SellerOrderDetailDto> GetMySellerOrderByIdAsync(
        long sellerOrderId,
        CancellationToken cancellationToken = default)
    {
        var sellerId = await RequireSellerIdAsync(cancellationToken);
        return await _orderRepository.GetSellerOrderDetailAsync(sellerId, sellerOrderId, cancellationToken)
            ?? throw new NotFoundException("SellerOrder", sellerOrderId);
    }

    public async Task<SellerOrderDetailDto> ConfirmSellerOrderAsync(
        long sellerOrderId,
        CancellationToken cancellationToken = default)
    {
        var approvedSeller = await _approvedSellerResolver.RequireApprovedSellerAsync(cancellationToken);
        var sellerId = approvedSeller.SellerId;
        var userId = _currentUser.UserId ?? throw BusinessException.Unauthorized();
        var now = DateTime.UtcNow;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var sellerOrder = await _orderRepository.GetSellerOrderWithOrderAsync(sellerOrderId, ct);
            if (sellerOrder == null || sellerOrder.SellerId != sellerId)
            {
                throw new NotFoundException("SellerOrder", sellerOrderId);
            }

            if (sellerOrder.Status != SellerOrderStatuses.Pending)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể xác nhận đơn con ở trạng thái Pending (hiện tại: '{sellerOrder.Status}').",
                    409);
            }

            if (sellerOrder.Order.OrderStatus == OrderStatuses.Cancelled ||
                sellerOrder.Order.OrderStatus == OrderStatuses.Expired)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Không thể xác nhận vì đơn tổng đang ở trạng thái '{sellerOrder.Order.OrderStatus}'.",
                    409);
            }

            if (sellerOrder.Order.OrderStatus == OrderStatuses.PendingPayment)
            {
                if (sellerOrder.Order.ExpiresAt.HasValue && sellerOrder.Order.ExpiresAt.Value <= now)
                {
                    throw new BusinessException(
                        ErrorCodes.OrderExpired,
                        "Đơn hàng đã quá hạn thanh toán, không thể xác nhận.",
                        409);
                }

                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    "Đơn hàng chưa được thanh toán, không thể xác nhận.",
                    409);
            }

            var hasFulfillablePayment = sellerOrder.Order.Payments.Any(p =>
                p.PaymentMethod == PaymentMethods.COD ||
                p.PaymentStatus == PaymentStatuses.Paid ||
                p.PaymentStatus == PaymentStatuses.PartiallyRefunded);

            if (!hasFulfillablePayment)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    "Đơn hàng chưa hoàn tất thanh toán (hoặc không phải COD), không thể xác nhận.",
                    409);
            }

            sellerOrder.Status = SellerOrderStatuses.Confirmed;
            sellerOrder.UpdatedAt = now;

            await _trackingEventWriter.WriteOrderStatusEventAsync(
                sellerOrder.OrderId,
                sellerOrder.SellerOrderId,
                SellerOrderStatuses.Pending,
                SellerOrderStatuses.Confirmed,
                "Seller xác nhận đơn con",
                userId,
                now,
                ct);

            var nextOrderStatus = OrderStatusCalculator.ComputeAggregateOrderStatus(sellerOrder.Order);
            if (nextOrderStatus != sellerOrder.Order.OrderStatus)
            {
                var prevOrderStatus = sellerOrder.Order.OrderStatus;
                sellerOrder.Order.OrderStatus = nextOrderStatus;
                sellerOrder.Order.UpdatedAt = now;

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    sellerOrder.OrderId,
                    null,
                    prevOrderStatus,
                    nextOrderStatus,
                    "Đồng bộ trạng thái tổng hợp từ đơn con",
                    userId,
                    now,
                    ct);
            }

            // Tự sinh Phiếu xuất kho (Draft) từ các dòng giữ chỗ Active của đơn con này.
            // Nếu phiếu xuất trước đã bị hủy khiến reservation đã bị Release, tự động giữ chỗ lại từ tồn khả dụng trong kho.
            if (sellerOrder.WarehouseId.HasValue &&
                !await _issueRepository.ExistsForSellerOrderAsync(sellerOrder.SellerOrderId, ct))
            {
                var itemIds = sellerOrder.Items.Select(i => i.OrderItemId).ToList();
                var reservations = await _orderRepository.GetActiveReservationsByOrderItemsAsync(itemIds, ct);

                if (reservations.Count == 0 && sellerOrder.Items.Count > 0)
                {
                    var warehouseId = sellerOrder.WarehouseId.Value;
                    var plannedBins = new List<(OrderItem Item, List<(Inventory Bin, int Qty)> Bins)>();

                    foreach (var item in sellerOrder.Items)
                    {
                        var candidateBins = (await _orderRepository.GetSellablePlatformInventoriesAsync(item.VariantId, ct))
                            .Where(i => i.WarehouseId == warehouseId)
                            .ToList();

                        var remaining = item.Quantity;
                        var picked = new List<(Inventory Bin, int Qty)>();
                        foreach (var bin in candidateBins)
                        {
                            if (remaining <= 0) break;
                            var available = bin.QuantityOnHand - bin.QuantityReserved;
                            if (available <= 0) continue;

                            var take = Math.Min(remaining, available);
                            picked.Add((bin, take));
                            remaining -= take;
                        }

                        if (remaining > 0)
                        {
                            throw new BusinessException(
                                ErrorCodes.InsufficientStock,
                                $"Sản phẩm (Variant #{item.VariantId}) không đủ tồn kho khả dụng tại kho #{warehouseId} để giữ chỗ lại cho đơn con #{sellerOrder.SellerOrderId}.",
                                409);
                        }

                        plannedBins.Add((item, picked));
                    }

                    var reallocated = new List<StockReservation>();
                    foreach (var (item, bins) in plannedBins)
                    {
                        foreach (var (bin, take) in bins)
                        {
                            await _inventoryLedgerService.ReserveStockAtomicAsync(
                                bin.InventoryId,
                                take,
                                item.OrderItemId,
                                userId,
                                $"Giữ chỗ lại khi xác nhận đơn con #{sellerOrder.SellerOrderId} ({sellerOrder.Order.OrderCode})",
                                ct);

                            var reservation = new StockReservation
                            {
                                OrderItemId = item.OrderItemId,
                                WarehouseId = bin.WarehouseId,
                                LocationId = bin.LocationId,
                                VariantId = item.VariantId,
                                Quantity = take,
                                Status = ReservationStatuses.Active,
                                ExpiresAt = null,
                                CreatedAt = now
                            };
                            await _orderRepository.AddStockReservationAsync(reservation, ct);
                            reallocated.Add(reservation);
                        }
                    }

                    await _unitOfWork.SaveChangesAsync(ct);
                    reservations = reallocated;
                }
                if (reservations.Count > 0)
                {
                    var issue = new InventoryIssue
                    {
                        WarehouseId = sellerOrder.WarehouseId.Value,
                        SellerOrderId = sellerOrder.SellerOrderId,
                        IssueCode = $"PX-{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                        IssueType = IssueTypes.OrderFulfillment,
                        Status = IssueStatuses.Draft,
                        Note = $"Phiếu xuất tự sinh cho đơn con #{sellerOrder.SellerOrderId} ({sellerOrder.Order.OrderCode})",
                        CreatedBy = userId,
                        CreatedAt = now,
                        Details = reservations.Select(r => new IssueDetail
                        {
                            WarehouseId = r.WarehouseId,
                            VariantId = r.VariantId,
                            LocationId = r.LocationId,
                            Quantity = r.Quantity,
                            PickedQuantity = 0,
                            ReservationId = r.ReservationId
                        }).ToList()
                    };

                    await _issueRepository.AddAsync(issue, ct);

                    if (_notificationService != null)
                    {
                        await _notificationService.CreateForRolesAsync(
                            [RoleNames.WarehouseStaff, RoleNames.WarehouseManager],
                            NotificationTypes.WarehouseIssueToPick,
                            $"Phiếu xuất mới {issue.IssueCode} cần soạn",
                            $"Đơn con #{sellerOrder.SellerOrderId} ({sellerOrder.Order.OrderCode}) đã được người bán xác nhận.",
                            "/warehouse/issues",
                            ct);
                    }
                }
            }

            if (_notificationService != null)
            {
                await _notificationService.CreateForUserAsync(
                    sellerOrder.Order.CustomerId,
                    NotificationTypes.OrderConfirmed,
                    $"Người bán đã xác nhận đơn {sellerOrder.Order.OrderCode}",
                    $"Kiện hàng #{sellerOrder.SellerOrderId} đã được xác nhận và chuyển sang kho chuẩn bị.",
                    $"/orders/{sellerOrder.OrderId}",
                    sendCustomerEmailIfImportant: true,
                    ct);
            }
            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _orderRepository.GetSellerOrderDetailAsync(sellerId, sellerOrderId, cancellationToken)
            ?? throw new NotFoundException("SellerOrder", sellerOrderId);
    }

    public async Task<SellerOrderDetailDto> CancelSellerOrderAsync(
        long sellerOrderId,
        CancelSellerOrderRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _cancelValidator.ValidateAndThrowAsync(request, cancellationToken);
        var approvedSeller = await _approvedSellerResolver.RequireApprovedSellerAsync(cancellationToken);
        var sellerId = approvedSeller.SellerId;
        var userId = _currentUser.UserId ?? throw BusinessException.Unauthorized();

        var now = DateTime.UtcNow;
        var reason = request.Reason.Trim();

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var sellerOrder = await _orderRepository.GetSellerOrderWithOrderAsync(sellerOrderId, ct);
            if (sellerOrder == null || sellerOrder.SellerId != sellerId)
            {
                throw new NotFoundException("SellerOrder", sellerOrderId);
            }

            if (SellerOrderStatuses.NonCancellable.Contains(sellerOrder.Status))
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Không thể hủy đơn con ở trạng thái '{sellerOrder.Status}'.",
                    409);
            }

            var linkedIssues = await _issueRepository.GetBySellerOrderIdsAsync([sellerOrder.SellerOrderId], ct);
            if (linkedIssues.Any(i => i.Status == IssueStatuses.Dispatched))
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    "Không thể hủy đơn con vì phiếu xuất kho đã hoàn tất xuất hàng.",
                    409);
            }

            var cancelledIssueCodes = new List<string>();
            foreach (var linkedIssue in linkedIssues.Where(i => i.Status != IssueStatuses.Cancelled))
            {
                linkedIssue.Status = IssueStatuses.Cancelled;
                cancelledIssueCodes.Add(linkedIssue.IssueCode);
                var cancelNote = $"Tự động hủy do Seller hủy đơn con #{sellerOrder.SellerOrderId}: {reason}";
                var combined = string.IsNullOrWhiteSpace(linkedIssue.Note)
                    ? cancelNote
                    : $"{linkedIssue.Note} | {cancelNote}";
                linkedIssue.Note = combined.Length <= 500 ? combined : combined[..500];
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
                    userId,
                    $"Seller hủy đơn con #{sellerOrder.SellerOrderId}: {reason}",
                    ct);

                reservation.Status = ReservationStatuses.Released;
                reservation.ResolvedAt = now;
            }

            var prevSoStatus = sellerOrder.Status;
            sellerOrder.Status = SellerOrderStatuses.Cancelled;
            sellerOrder.CancelReason = reason;
            sellerOrder.CancelledBy = userId;
            sellerOrder.CancelledAt = now;
            sellerOrder.UpdatedAt = now;

            await _trackingEventWriter.WriteOrderStatusEventAsync(
                sellerOrder.OrderId,
                sellerOrder.SellerOrderId,
                prevSoStatus,
                SellerOrderStatuses.Cancelled,
                reason,
                userId,
                now,
                ct);

            decimal createdRefundAmount = 0m;
            var paidPayment = sellerOrder.Order.Payments.FirstOrDefault(p =>
                p.PaymentMethod != PaymentMethods.COD &&
                (p.PaymentStatus == PaymentStatuses.Paid || p.PaymentStatus == PaymentStatuses.PartiallyRefunded));
            if (paidPayment != null)
            {
                var lockedPayment = await _refundRepository.GetPaymentForUpdateAsync(paidPayment.PaymentId, ct)
                    ?? paidPayment;
                var existingRefunds = await _refundRepository.GetTotalNonRejectedRefundsForPaymentAsync(lockedPayment.PaymentId, ct);
                var remainingRefundable = Math.Max(0m, lockedPayment.Amount - existingRefunds);
                var allCancelled = sellerOrder.Order.SellerOrders.All(s => s.Status == SellerOrderStatuses.Cancelled);
                var netSoAmount = OrderRefundCalculator.ComputeSellerOrderNetPaid(sellerOrder.Order, sellerOrder);
                decimal refundAmount;
                if (allCancelled)
                {
                    var targetRefund = netSoAmount + sellerOrder.Order.ShippingFee;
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
                        Reason = $"Hoàn tiền do Seller hủy đơn con #{sellerOrder.SellerOrderId}: {reason}",
                        RefundStatus = RefundStatuses.Pending,
                        CreatedAt = now
                    }, ct);
                    createdRefundAmount = refundAmount;
                }
            }

            var nextOrderStatus = OrderStatusCalculator.ComputeAggregateOrderStatus(sellerOrder.Order);
            if (_promotionService != null)
            {
                var allCancelled = sellerOrder.Order.SellerOrders.All(s => s.Status == SellerOrderStatuses.Cancelled);
                var cancelledItems = sellerOrder.Items
                    .Select(i => (i.VariantId, i.UnitPrice, i.Quantity))
                    .ToList();
                await _promotionService.ReleasePromotionsForCancelledOrderAsync(
                    sellerOrder.OrderId,
                    sellerOrder.Order.CreatedAt,
                    [sellerOrder.SellerOrderId],
                    allCancelled,
                    cancelledItems,
                    ct);
            }

            if (nextOrderStatus != sellerOrder.Order.OrderStatus)
            {
                var prevOrderStatus = sellerOrder.Order.OrderStatus;
                sellerOrder.Order.OrderStatus = nextOrderStatus;
                sellerOrder.Order.UpdatedAt = now;
                if (nextOrderStatus == OrderStatuses.Cancelled)
                {
                    sellerOrder.Order.CancelReason = reason;
                    sellerOrder.Order.CancelledBy = userId;
                    sellerOrder.Order.CancelledAt = now;
                }

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    sellerOrder.OrderId,
                    null,
                    prevOrderStatus,
                    nextOrderStatus,
                    $"Đồng bộ từ đơn con #{sellerOrder.SellerOrderId} bị hủy",
                    userId,
                    now,
                    ct);
            }

            if (_notificationService != null)
            {
                await _notificationService.CreateForUserAsync(
                    sellerOrder.Order.CustomerId,
                    NotificationTypes.OrderCancelled,
                    $"Đơn hàng {sellerOrder.Order.OrderCode} có kiện bị hủy",
                    $"Người bán đã hủy kiện hàng #{sellerOrder.SellerOrderId}. Lý do: {reason}",
                    $"/orders/{sellerOrder.OrderId}",
                    sendCustomerEmailIfImportant: true,
                    ct);

                if (cancelledIssueCodes.Count > 0)
                {
                    await _notificationService.CreateForRolesAsync(
                        [RoleNames.WarehouseStaff, RoleNames.WarehouseManager],
                        NotificationTypes.WarehouseIssueCancelled,
                        $"Phiếu xuất bị hủy do Seller hủy kiện #{sellerOrder.SellerOrderId}",
                        $"Các phiếu xuất {string.Join(", ", cancelledIssueCodes)} (đơn {sellerOrder.Order.OrderCode}) đã tự động hủy. Vui lòng dừng soạn hàng.",
                        "/warehouse/issues",
                        ct);
                }

                if (createdRefundAmount > 0m)
                {
                    await _notificationService.CreateForRolesAsync(
                        [RoleNames.Admin],
                        NotificationTypes.AdminRefundPending,
                        $"Yêu cầu hoàn tiền mới cho đơn {sellerOrder.Order.OrderCode}",
                        $"Người bán đã hủy kiện #{sellerOrder.SellerOrderId} (đã thanh toán). Số tiền chờ duyệt hoàn: {createdRefundAmount:N0}₫.",
                        "/admin/refunds",
                        ct);
                }
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _orderRepository.GetSellerOrderDetailAsync(sellerId, sellerOrderId, cancellationToken)
            ?? throw new NotFoundException("SellerOrder", sellerOrderId);
    }

    private async Task<long> RequireSellerIdAsync(CancellationToken cancellationToken)
    {
        return await _currentUser.GetSellerIdAsync(cancellationToken)
            ?? throw BusinessException.Forbidden("Tài khoản hiện tại chưa có hồ sơ Seller.");
    }
}
