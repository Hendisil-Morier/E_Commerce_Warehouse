using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Warehouse;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;

namespace ECommerceWarehouse.Application.Services;

public class IssueService : IIssueService
{
    private readonly IInventoryIssueRepository _issueRepository;
    private readonly IOrderRepository _orderRepository;
    private readonly IInventoryLedgerService _inventoryLedgerService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IValidator<IssueQueryDto> _queryValidator;
    private readonly IValidator<ScanIssueLineRequestDto> _scanValidator;
    private readonly ITrackingPositionService _trackingPositionService;
    private readonly ITrackingEventWriter _trackingEventWriter;
    private readonly INotificationService? _notificationService;

    public IssueService(
        IInventoryIssueRepository issueRepository,
        IOrderRepository orderRepository,
        IInventoryLedgerService inventoryLedgerService,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IValidator<IssueQueryDto> queryValidator,
        IValidator<ScanIssueLineRequestDto> scanValidator,
        ITrackingPositionService? trackingPositionService = null,
        ITrackingEventWriter? trackingEventWriter = null,
        INotificationService? notificationService = null)
    {
        _issueRepository = issueRepository;
        _orderRepository = orderRepository;
        _inventoryLedgerService = inventoryLedgerService;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _queryValidator = queryValidator;
        _scanValidator = scanValidator;
        _trackingPositionService = trackingPositionService ?? new TrackingPositionService();
        _trackingEventWriter = trackingEventWriter ?? new TrackingEventWriter(orderRepository);
        _notificationService = notificationService;
    }

    public async Task<PagedResult<IssueDto>> GetIssuesAsync(
        IssueQueryDto query,
        CancellationToken cancellationToken = default)
    {
        await _queryValidator.ValidateAndThrowAsync(query, cancellationToken);
        return await _issueRepository.GetPagedAsync(query, cancellationToken);
    }

    public async Task<IssueDto> GetIssueByIdAsync(long issueId, CancellationToken cancellationToken = default)
    {
        return await _issueRepository.GetDtoByIdAsync(issueId, cancellationToken)
            ?? throw new NotFoundException("InventoryIssue", issueId);
    }

    public async Task<IssueDto> CreateManualIssueAsync(
        CreateManualIssueRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();

        if (!IssueTypes.RequireApproval.Contains(request.IssueType))
        {
            throw new BusinessException(
                ErrorCodes.ValidationError,
                $"Loại phiếu xuất đặc biệt phải thuộc nhóm: {string.Join(", ", IssueTypes.RequireApproval)}.",
                400);
        }

        var note = request.Note?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(note))
        {
            throw new BusinessException(
                ErrorCodes.ValidationError,
                "Vui lòng nhập lý do/ghi chú khi tạo phiếu xuất đặc biệt.",
                400);
        }

        if (request.Details == null || request.Details.Count == 0)
        {
            throw new BusinessException(
                ErrorCodes.ValidationError,
                "Phiếu xuất kho phải có ít nhất 1 dòng hàng.",
                400);
        }

        if (!await _issueRepository.WarehouseExistsAsync(request.WarehouseId, cancellationToken))
        {
            throw new NotFoundException("Warehouse", request.WarehouseId);
        }

        var seenKeys = new HashSet<(long LocationId, long VariantId)>();
        foreach (var line in request.Details)
        {
            if (line.Quantity <= 0)
            {
                throw new BusinessException(ErrorCodes.ValidationError, "Số lượng xuất phải lớn hơn 0.", 400);
            }

            if (!seenKeys.Add((line.LocationId, line.VariantId)))
            {
                throw new BusinessException(
                    ErrorCodes.ValidationError,
                    $"Bị trùng cặp vị trí #{line.LocationId} và biến thể #{line.VariantId} trong phiếu xuất.",
                    400);
            }

            if (!await _issueRepository.LocationBelongsToWarehouseAsync(line.LocationId, request.WarehouseId, cancellationToken))
            {
                throw new BusinessException(
                    ErrorCodes.InvalidLocation,
                    $"Vị trí #{line.LocationId} không thuộc kho #{request.WarehouseId} hoặc đang ngừng hoạt động.",
                    409);
            }

            var available = await _issueRepository.GetAvailableQuantityAsync(
                request.WarehouseId, line.LocationId, line.VariantId, cancellationToken);
            if (available < line.Quantity)
            {
                throw new BusinessException(
                    ErrorCodes.InsufficientStock,
                    $"Tồn khả dụng tại vị trí #{line.LocationId} cho biến thể #{line.VariantId} chỉ còn {available}, không đủ để xuất {line.Quantity}.",
                    409);
            }
        }

        var now = DateTime.UtcNow;
        long createdIssueId = 0;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var issue = new Domain.Entities.Warehouse.InventoryIssue
            {
                WarehouseId = request.WarehouseId,
                SellerOrderId = null,
                IssueCode = $"PX-{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                IssueType = request.IssueType,
                Status = IssueStatuses.Draft,
                Note = note.Length <= 500 ? note : note[..500],
                CreatedBy = userId,
                CreatedAt = now,
                Details = request.Details.Select(d => new Domain.Entities.Warehouse.IssueDetail
                {
                    WarehouseId = request.WarehouseId,
                    LocationId = d.LocationId,
                    VariantId = d.VariantId,
                    Quantity = d.Quantity,
                    PickedQuantity = 0,
                    ReservationId = null
                }).ToList()
            };

            await _issueRepository.AddAsync(issue, ct);

            if (_notificationService != null)
            {
                await _notificationService.CreateForRolesAsync(
                    [RoleNames.WarehouseManager],
                    NotificationTypes.WarehouseIssueToPick,
                    $"Phiếu xuất đặc biệt {issue.IssueCode} chờ duyệt",
                    $"Loại: {issue.IssueType} — {issue.Note}",
                    "/warehouse/issues",
                    ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);
            createdIssueId = issue.IssueId;
        }, cancellationToken);

        return await _issueRepository.GetDtoByIdAsync(createdIssueId, cancellationToken)
            ?? throw new NotFoundException("InventoryIssue", createdIssueId);
    }

    public async Task<IssueDto> ApproveAsync(long issueId, CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var issue = await _issueRepository.GetByIdWithDetailsForUpdateAsync(issueId, ct)
                ?? throw new NotFoundException("InventoryIssue", issueId);

            if (issue.Status != IssueStatuses.Draft)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể duyệt phiếu xuất ở trạng thái Draft (hiện tại: '{issue.Status}').",
                    409);
            }

            EnsureLinkedOrderNotCancelled(issue);

            if (issue.CreatedBy == userId)
            {
                throw new BusinessException(
                    ErrorCodes.SelfApprovalNotAllowed,
                    "Người tạo phiếu xuất không được tự duyệt chính phiếu đó.",
                    409);
            }

            issue.Status = IssueStatuses.Approved;
            issue.ApprovedBy = userId;
            issue.ApprovedAt = DateTime.UtcNow;

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _issueRepository.GetDtoByIdAsync(issueId, cancellationToken)
            ?? throw new NotFoundException("InventoryIssue", issueId);
    }

    public async Task<IssueDto> StartPickingAsync(long issueId, CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var now = DateTime.UtcNow;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var issue = await _issueRepository.GetByIdWithDetailsForUpdateAsync(issueId, ct)
                ?? throw new NotFoundException("InventoryIssue", issueId);

            if (issue.Status != IssueStatuses.Approved)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể bắt đầu soạn hàng từ trạng thái Approved (hiện tại: '{issue.Status}').",
                    409);
            }

            EnsureLinkedOrderNotCancelled(issue);

            issue.Status = IssueStatuses.Picking;

            if (issue.SellerOrder != null && issue.SellerOrder.Status == SellerOrderStatuses.Confirmed)
            {
                issue.SellerOrder.Status = SellerOrderStatuses.Preparing;
                issue.SellerOrder.UpdatedAt = now;

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    issue.SellerOrder.OrderId,
                    issue.SellerOrder.SellerOrderId,
                    SellerOrderStatuses.Confirmed,
                    SellerOrderStatuses.Preparing,
                    $"Kho bắt đầu soạn hàng ({issue.IssueCode})",
                    userId,
                    now,
                    ct);

                if (_notificationService != null && issue.SellerOrder.Order != null)
                {
                    await _notificationService.CreateForUserAsync(
                        issue.SellerOrder.Order.CustomerId,
                        NotificationTypes.OrderPreparing,
                        $"Kho đang soạn hàng cho đơn {issue.SellerOrder.Order.OrderCode}",
                        $"Phiếu xuất {issue.IssueCode} đang được nhân viên kho chuẩn bị.",
                        $"/orders/{issue.SellerOrder.OrderId}",
                        cancellationToken: ct);
                }
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _issueRepository.GetDtoByIdAsync(issueId, cancellationToken)
            ?? throw new NotFoundException("InventoryIssue", issueId);
    }

    public async Task<IssueDto> ScanLineAsync(
        long issueId,
        long lineId,
        ScanIssueLineRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _scanValidator.ValidateAndThrowAsync(request, cancellationToken);
        RequireCurrentUserId();

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var issue = await _issueRepository.GetByIdWithDetailsForUpdateAsync(issueId, ct)
                ?? throw new NotFoundException("InventoryIssue", issueId);

            if (issue.Status != IssueStatuses.Picking)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ được quét mã lấy hàng khi phiếu xuất đang ở trạng thái Picking (hiện tại: '{issue.Status}').",
                    409);
            }

            EnsureLinkedOrderNotCancelled(issue);

            var line = issue.Details.FirstOrDefault(d => d.IssueDetailId == lineId)
                ?? throw new NotFoundException("IssueDetail", lineId);

            var code = request.Code.Trim();
            var matchesSku = string.Equals(line.Variant.SKU, code, StringComparison.OrdinalIgnoreCase);
            var matchesBarcode = !string.IsNullOrWhiteSpace(line.Variant.Barcode) &&
                                 string.Equals(line.Variant.Barcode, code, StringComparison.OrdinalIgnoreCase);

            if (!matchesSku && !matchesBarcode)
            {
                throw new BusinessException(
                    ErrorCodes.ValidationError,
                    $"Mã quét '{code}' không khớp với SKU ({line.Variant.SKU}) hoặc Barcode của dòng hàng.",
                    400);
            }

            if (line.PickedQuantity + request.Quantity > line.Quantity)
            {
                throw new BusinessException(
                    ErrorCodes.BusinessRuleViolation,
                    $"Số lượng quét vượt quá yêu cầu (đã lấy: {line.PickedQuantity}, cần: {line.Quantity}).",
                    409);
            }

            line.PickedQuantity += request.Quantity;
            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _issueRepository.GetDtoByIdAsync(issueId, cancellationToken)
            ?? throw new NotFoundException("InventoryIssue", issueId);
    }

    public async Task<IssueDto> PackAsync(long issueId, CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var now = DateTime.UtcNow;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var issue = await _issueRepository.GetByIdWithDetailsForUpdateAsync(issueId, ct)
                ?? throw new NotFoundException("InventoryIssue", issueId);

            if (issue.Status != IssueStatuses.Picking)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể đóng gói khi phiếu đang ở trạng thái Picking (hiện tại: '{issue.Status}').",
                    409);
            }

            EnsureLinkedOrderNotCancelled(issue);

            if (issue.Details.Any(d => d.PickedQuantity < d.Quantity))
            {
                throw new BusinessException(
                    ErrorCodes.BusinessRuleViolation,
                    "Chưa lấy đủ số lượng cho tất cả các dòng hàng, không thể đóng gói.",
                    409);
            }

            issue.Status = IssueStatuses.Packed;

            if (issue.SellerOrder != null &&
                (issue.SellerOrder.Status == SellerOrderStatuses.Preparing ||
                 issue.SellerOrder.Status == SellerOrderStatuses.Confirmed))
            {
                var prevStatus = issue.SellerOrder.Status;
                issue.SellerOrder.Status = SellerOrderStatuses.ReadyToShip;
                issue.SellerOrder.UpdatedAt = now;

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    issue.SellerOrder.OrderId,
                    issue.SellerOrder.SellerOrderId,
                    prevStatus,
                    SellerOrderStatuses.ReadyToShip,
                    $"Kho đã đóng gói xong ({issue.IssueCode})",
                    userId,
                    now,
                    ct);

                if (_notificationService != null && issue.SellerOrder.Order != null)
                {
                    await _notificationService.CreateForUserAsync(
                        issue.SellerOrder.Order.CustomerId,
                        NotificationTypes.OrderPreparing,
                        $"Đơn {issue.SellerOrder.Order.OrderCode} đã đóng gói xong",
                        "Kiện hàng đã đóng gói hoàn tất và sẵn sàng bàn giao đơn vị vận chuyển.",
                        $"/orders/{issue.SellerOrder.OrderId}",
                        cancellationToken: ct);
                }
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _issueRepository.GetDtoByIdAsync(issueId, cancellationToken)
            ?? throw new NotFoundException("InventoryIssue", issueId);
    }

    public async Task<IssueDto> DispatchAsync(long issueId, CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var now = DateTime.UtcNow;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var issue = await _issueRepository.GetByIdWithDetailsForUpdateAsync(issueId, ct)
                ?? throw new NotFoundException("InventoryIssue", issueId);

            if (issue.Status != IssueStatuses.Packed)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể xuất kho khi phiếu đang ở trạng thái Packed (hiện tại: '{issue.Status}').",
                    409);
            }

            EnsureLinkedOrderNotCancelled(issue);

            if (IssueTypes.RequireApproval.Contains(issue.IssueType) && !issue.ApprovedBy.HasValue)
            {
                throw new BusinessException(
                    ErrorCodes.BusinessRuleViolation,
                    $"Phiếu xuất loại '{issue.IssueType}' bắt buộc phải có người duyệt trước khi xuất kho.",
                    409);
            }

            foreach (var detail in issue.Details)
            {
                if (detail.ReservationId.HasValue)
                {
                    if (detail.Reservation == null || detail.Reservation.Status != ReservationStatuses.Active)
                    {
                        throw new BusinessException(
                            ErrorCodes.BusinessRuleViolation,
                            $"Giữ chỗ tồn kho #{detail.ReservationId.Value} không còn ở trạng thái Active (hiện tại: '{detail.Reservation?.Status ?? "null"}'), không thể xuất kho.",
                            409);
                    }

                    if (detail.Reservation.LocationId != detail.LocationId ||
                        detail.Reservation.VariantId != detail.VariantId ||
                        detail.Reservation.Quantity != detail.Quantity)
                    {
                        throw new BusinessException(
                            ErrorCodes.BusinessRuleViolation,
                            $"Chi tiết phiếu xuất #{detail.IssueDetailId} không khớp với giữ chỗ tồn kho #{detail.ReservationId.Value}.",
                            409);
                    }
                }
            }

            foreach (var detail in issue.Details)
            {
                if (detail.ReservationId.HasValue)
                {
                    await _inventoryLedgerService.DispatchReservedStockAsync(
                        detail.LocationId,
                        detail.VariantId,
                        detail.Quantity,
                        issue.IssueId,
                        userId,
                        $"Xuất kho theo phiếu {issue.IssueCode}",
                        ct);

                    if (detail.Reservation != null && detail.Reservation.Status == ReservationStatuses.Active)
                    {
                        detail.Reservation.Status = ReservationStatuses.Consumed;
                        detail.Reservation.ResolvedAt = now;
                    }
                }
                else
                {
                    await _inventoryLedgerService.AdjustOnHandAsync(
                        detail.WarehouseId,
                        detail.LocationId,
                        detail.VariantId,
                        -detail.Quantity,
                        StockMovementTypes.Issue,
                        StockReferenceTypes.Issue,
                        issue.IssueId,
                        userId,
                        $"Xuất kho ({issue.IssueType}) theo phiếu {issue.IssueCode}",
                        ct);
                }
            }

            issue.Status = IssueStatuses.Dispatched;
            issue.DispatchedBy = userId;
            issue.DispatchedAt = now;

            if (issue.SellerOrder != null)
            {
                var prevSoStatus = issue.SellerOrder.Status;
                issue.SellerOrder.Status = SellerOrderStatuses.Shipped;
                issue.SellerOrder.UpdatedAt = now;

                foreach (var shipment in issue.SellerOrder.Shipments)
                {
                    shipment.ShippedAt ??= now;
                    shipment.EstimatedDeliveryAt ??= _trackingPositionService.CalculateEstimatedDeliveryAt(
                        shipment.ShippedAt.Value,
                        issue.SellerOrder.Warehouse?.Latitude,
                        issue.SellerOrder.Warehouse?.Longitude,
                        issue.SellerOrder.Order?.ShippingLatitude,
                        issue.SellerOrder.Order?.ShippingLongitude);
                    shipment.UpdatedAt = now;
                }

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    issue.SellerOrder.OrderId,
                    issue.SellerOrder.SellerOrderId,
                    prevSoStatus,
                    SellerOrderStatuses.Shipped,
                    $"Kho đã xuất hàng ({issue.IssueCode})",
                    userId,
                    now,
                    ct);

                if (issue.SellerOrder.Order != null)
                {
                    var nextOrderStatus = OrderStatusCalculator.ComputeAggregateOrderStatus(issue.SellerOrder.Order);
                    if (nextOrderStatus != issue.SellerOrder.Order.OrderStatus)
                    {
                        var prevOrderStatus = issue.SellerOrder.Order.OrderStatus;
                        issue.SellerOrder.Order.OrderStatus = nextOrderStatus;
                        issue.SellerOrder.Order.UpdatedAt = now;

                        await _trackingEventWriter.WriteOrderStatusEventAsync(
                            issue.SellerOrder.OrderId,
                            null,
                            prevOrderStatus,
                            nextOrderStatus,
                            $"Đồng bộ từ phiếu xuất {issue.IssueCode}",
                            userId,
                            now,
                            ct);
                    }

                    if (_notificationService != null)
                    {
                        await _notificationService.CreateForUserAsync(
                            issue.SellerOrder.Order.CustomerId,
                            NotificationTypes.OrderShipped,
                            $"Đơn {issue.SellerOrder.Order.OrderCode} đã xuất kho",
                            $"Kiện hàng đã xuất kho ({issue.IssueCode}) và bàn giao cho đơn vị vận chuyển.",
                            $"/orders/{issue.SellerOrder.OrderId}",
                            sendCustomerEmailIfImportant: true,
                            ct);
                    }
                }
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _issueRepository.GetDtoByIdAsync(issueId, cancellationToken)
            ?? throw new NotFoundException("InventoryIssue", issueId);
    }

    public async Task<IssueDto> CancelAsync(
        long issueId,
        CancelIssueRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var userId = RequireCurrentUserId();
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(reason) || reason.Length > 300)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Lý do hủy phiếu xuất phải từ 1 đến 300 ký tự.", 400);
        }

        var now = DateTime.UtcNow;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var issue = await _issueRepository.GetByIdWithDetailsForUpdateAsync(issueId, ct)
                ?? throw new NotFoundException("InventoryIssue", issueId);

            if (issue.Status is IssueStatuses.Dispatched or IssueStatuses.Cancelled)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Không thể hủy phiếu xuất ở trạng thái '{issue.Status}'.",
                    409);
            }

            foreach (var detail in issue.Details)
            {
                if (detail.Reservation != null && detail.Reservation.Status == ReservationStatuses.Active)
                {
                    await _inventoryLedgerService.ReleaseReservationAsync(
                        detail.LocationId,
                        detail.VariantId,
                        detail.Reservation.Quantity,
                        detail.Reservation.OrderItemId,
                        userId,
                        $"Hủy phiếu xuất {issue.IssueCode}: {reason}",
                        ct);

                    detail.Reservation.Status = ReservationStatuses.Released;
                    detail.Reservation.ResolvedAt = now;
                }
            }

            issue.Status = IssueStatuses.Cancelled;
            issue.Note = string.IsNullOrWhiteSpace(issue.Note)
                ? $"Hủy: {reason}"
                : $"{issue.Note} | Hủy: {reason}";

            if (issue.SellerOrder != null &&
                issue.SellerOrder.Status != SellerOrderStatuses.Cancelled &&
                issue.SellerOrder.Status != SellerOrderStatuses.Shipped &&
                issue.SellerOrder.Status != SellerOrderStatuses.Delivered)
            {
                var prevSoStatus = issue.SellerOrder.Status;
                issue.SellerOrder.Status = SellerOrderStatuses.Pending;
                issue.SellerOrder.UpdatedAt = now;

                await _trackingEventWriter.WriteOrderStatusEventAsync(
                    issue.SellerOrder.OrderId,
                    issue.SellerOrder.SellerOrderId,
                    prevSoStatus,
                    SellerOrderStatuses.Pending,
                    $"Phiếu xuất {issue.IssueCode} bị hủy: {reason}",
                    userId,
                    now,
                    ct);

                var nextOrderStatus = OrderStatusCalculator.ComputeAggregateOrderStatus(issue.SellerOrder.Order);
                if (nextOrderStatus != issue.SellerOrder.Order.OrderStatus)
                {
                    var prevOrderStatus = issue.SellerOrder.Order.OrderStatus;
                    issue.SellerOrder.Order.OrderStatus = nextOrderStatus;
                    issue.SellerOrder.Order.UpdatedAt = now;

                    await _trackingEventWriter.WriteOrderStatusEventAsync(
                        issue.SellerOrder.OrderId,
                        null,
                        prevOrderStatus,
                        nextOrderStatus,
                        $"Đồng bộ từ hủy phiếu xuất {issue.IssueCode}",
                        userId,
                        now,
                        ct);
                }
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _issueRepository.GetDtoByIdAsync(issueId, cancellationToken)
            ?? throw new NotFoundException("InventoryIssue", issueId);
    }

    private static void EnsureLinkedOrderNotCancelled(Domain.Entities.Warehouse.InventoryIssue issue)
    {
        if (issue.SellerOrder == null) return;

        if (issue.SellerOrder.Status == SellerOrderStatuses.Cancelled ||
            issue.SellerOrder.Order?.OrderStatus is OrderStatuses.Cancelled or OrderStatuses.Expired)
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"Đơn hàng liên kết với phiếu xuất '{issue.IssueCode}' đã bị hủy, không thể tiếp tục xử lý.",
                409);
        }
    }

    private long RequireCurrentUserId()
    {
        return _currentUser.UserId ?? throw BusinessException.Unauthorized();
    }
}
