using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;

namespace ECommerceWarehouse.Application.Services;

public class RefundService : IRefundService
{
    private readonly IRefundRepository _refundRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IValidator<RefundQueryDto> _queryValidator;
    private readonly IValidator<RejectRefundRequestDto> _rejectValidator;
    private readonly INotificationService? _notificationService;
    private readonly ITrackingEventWriter? _trackingEventWriter;

    public RefundService(
        IRefundRepository refundRepository,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IValidator<RefundQueryDto> queryValidator,
        IValidator<RejectRefundRequestDto> rejectValidator,
        INotificationService? notificationService = null,
        ITrackingEventWriter? trackingEventWriter = null)
    {
        _refundRepository = refundRepository;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _queryValidator = queryValidator;
        _rejectValidator = rejectValidator;
        _notificationService = notificationService;
        _trackingEventWriter = trackingEventWriter;
    }

    public async Task<PagedResult<RefundDto>> GetRefundsAsync(
        RefundQueryDto query,
        CancellationToken cancellationToken = default)
    {
        await _queryValidator.ValidateAndThrowAsync(query, cancellationToken);
        return await _refundRepository.GetPagedAsync(query, cancellationToken);
    }

    public async Task<RefundDto> ApproveAsync(long refundId, CancellationToken cancellationToken = default)
    {
        var adminId = RequireCurrentUserId();

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var refund = await _refundRepository.GetByIdWithDetailsForUpdateAsync(refundId, ct)
                ?? throw new NotFoundException("Refund", refundId);

            if (refund.RefundStatus != RefundStatuses.Pending)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể duyệt yêu cầu hoàn tiền ở trạng thái Pending (hiện tại: '{refund.RefundStatus}').",
                    409);
            }

            var payment = await _refundRepository.GetPaymentForUpdateAsync(refund.PaymentId, ct)
                ?? throw new NotFoundException("Payment", refund.PaymentId);

            var totalNonRejected = await _refundRepository.GetTotalNonRejectedRefundsForPaymentAsync(payment.PaymentId, ct);
            if (totalNonRejected > payment.Amount)
            {
                throw new BusinessException(
                    ErrorCodes.RefundExceedsPaid,
                    $"Tổng hoàn tiền ({totalNonRejected:N0}) vượt quá số đã thanh toán ({payment.Amount:N0}).",
                    409);
            }

            if (payment.PaymentStatus != PaymentStatuses.Paid &&
                payment.PaymentStatus != PaymentStatuses.PartiallyRefunded)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Không thể duyệt hoàn tiền cho giao dịch thanh toán ở trạng thái '{payment.PaymentStatus}'.",
                    409);
            }

            refund.RefundStatus = RefundStatuses.Approved;
            refund.ApprovedBy = adminId;

            if (_notificationService != null && refund.Payment?.Order != null)
            {
                await _notificationService.CreateForUserAsync(
                    refund.Payment.Order.CustomerId,
                    NotificationTypes.RefundUpdated,
                    $"Yêu cầu hoàn tiền #{refund.RefundId} đã được duyệt",
                    $"Yêu cầu hoàn tiền {refund.Amount:N0}₫ cho đơn {refund.Payment.Order.OrderCode} đã được phê duyệt và đang chờ chuyển khoản.",
                    $"/orders/{refund.Payment.OrderId}",
                    cancellationToken: ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _refundRepository.GetDtoByIdAsync(refundId, cancellationToken)
            ?? throw new NotFoundException("Refund", refundId);
    }

    public async Task<RefundDto> RejectAsync(
        long refundId,
        RejectRefundRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await _rejectValidator.ValidateAndThrowAsync(request, cancellationToken);
        var adminId = RequireCurrentUserId();

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var refund = await _refundRepository.GetByIdWithDetailsForUpdateAsync(refundId, ct)
                ?? throw new NotFoundException("Refund", refundId);

            if (refund.RefundStatus != RefundStatuses.Pending && refund.RefundStatus != RefundStatuses.Approved)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Không thể từ chối hoàn tiền ở trạng thái '{refund.RefundStatus}'.",
                    409);
            }

            refund.RefundStatus = RefundStatuses.Rejected;
            refund.Reason = request.Reason.Trim();
            refund.ApprovedBy = adminId;
            refund.ProcessedAt = DateTime.UtcNow;

            if (_notificationService != null && refund.Payment?.Order != null)
            {
                await _notificationService.CreateForUserAsync(
                    refund.Payment.Order.CustomerId,
                    NotificationTypes.RefundUpdated,
                    $"Yêu cầu hoàn tiền #{refund.RefundId} bị từ chối",
                    $"Yêu cầu hoàn tiền cho đơn {refund.Payment.Order.OrderCode} bị từ chối. Lý do: {refund.Reason}",
                    $"/orders/{refund.Payment.OrderId}",
                    cancellationToken: ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _refundRepository.GetDtoByIdAsync(refundId, cancellationToken)
            ?? throw new NotFoundException("Refund", refundId);
    }

    public async Task<RefundDto> CompleteAsync(long refundId, CancellationToken cancellationToken = default)
    {
        var adminId = RequireCurrentUserId();
        var now = DateTime.UtcNow;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var refund = await _refundRepository.GetByIdWithDetailsForUpdateAsync(refundId, ct)
                ?? throw new NotFoundException("Refund", refundId);

            if (refund.RefundStatus != RefundStatuses.Approved)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Chỉ có thể hoàn tất yêu cầu hoàn tiền đã Approved (hiện tại: '{refund.RefundStatus}').",
                    409);
            }

            var payment = await _refundRepository.GetPaymentForUpdateAsync(refund.PaymentId, ct)
                ?? throw new NotFoundException("Payment", refund.PaymentId);

            var totalNonRejected = await _refundRepository.GetTotalNonRejectedRefundsForPaymentAsync(payment.PaymentId, ct);
            if (totalNonRejected > payment.Amount)
            {
                throw new BusinessException(
                    ErrorCodes.RefundExceedsPaid,
                    $"Tổng hoàn tiền ({totalNonRejected:N0}) vượt quá số đã thanh toán ({payment.Amount:N0}).",
                    409);
            }

            if (payment.PaymentStatus != PaymentStatuses.Paid &&
                payment.PaymentStatus != PaymentStatuses.PartiallyRefunded)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidStatusTransition,
                    $"Không thể hoàn tất hoàn tiền cho giao dịch thanh toán ở trạng thái '{payment.PaymentStatus}'.",
                    409);
            }

            var totalCompletedBefore = await _refundRepository.GetTotalCompletedRefundsForPaymentAsync(
                payment.PaymentId, refund.RefundId, ct);
            var totalCompleted = totalCompletedBefore + refund.Amount;

            refund.RefundStatus = RefundStatuses.Completed;
            refund.ApprovedBy ??= adminId;
            refund.ProcessedAt = now;

            payment.PaymentStatus = totalCompleted >= payment.Amount
                ? PaymentStatuses.Refunded
                : PaymentStatuses.PartiallyRefunded;
            payment.UpdatedAt = now;

            if (refund.ReturnRequest != null)
            {
                refund.ReturnRequest.Status = ReturnStatuses.Completed;
                refund.ReturnRequest.UpdatedAt = now;

                if (refund.ReturnRequest.SellerOrder != null)
                {
                    var fullyReturned = await _refundRepository.IsSellerOrderFullyReturnedAsync(
                        refund.ReturnRequest.SellerOrderId,
                        refund.ReturnRequest.ReturnRequestId,
                        ct);

                    if (fullyReturned)
                    {
                        var prevSoStatus = refund.ReturnRequest.SellerOrder.Status;
                        refund.ReturnRequest.SellerOrder.Status = SellerOrderStatuses.Returned;
                        refund.ReturnRequest.SellerOrder.UpdatedAt = now;

                        if (_trackingEventWriter != null)
                        {
                            await _trackingEventWriter.WriteOrderStatusEventAsync(
                                refund.ReturnRequest.SellerOrder.OrderId,
                                refund.ReturnRequest.SellerOrder.SellerOrderId,
                                prevSoStatus,
                                SellerOrderStatuses.Returned,
                                $"Hoàn tất trả hàng và hoàn tiền #{refund.RefundId}",
                                adminId,
                                now,
                                ct);
                        }

                        if (refund.ReturnRequest.SellerOrder.Order != null)
                        {
                            var nextOrderStatus = OrderStatusCalculator.ComputeAggregateOrderStatus(refund.ReturnRequest.SellerOrder.Order);
                            if (nextOrderStatus != refund.ReturnRequest.SellerOrder.Order.OrderStatus)
                            {
                                var prevOrderStatus = refund.ReturnRequest.SellerOrder.Order.OrderStatus;
                                refund.ReturnRequest.SellerOrder.Order.OrderStatus = nextOrderStatus;
                                refund.ReturnRequest.SellerOrder.Order.UpdatedAt = now;

                                if (_trackingEventWriter != null)
                                {
                                    await _trackingEventWriter.WriteOrderStatusEventAsync(
                                        refund.ReturnRequest.SellerOrder.Order.OrderId,
                                        null,
                                        prevOrderStatus,
                                        nextOrderStatus,
                                        $"Đồng bộ từ hoàn tất trả hàng #{refund.ReturnRequest.ReturnRequestId}",
                                        adminId,
                                        now,
                                        ct);
                                }
                            }
                        }
                    }
                }
            }

            if (_notificationService != null && refund.Payment?.Order != null)
            {
                await _notificationService.CreateForUserAsync(
                    refund.Payment.Order.CustomerId,
                    NotificationTypes.RefundUpdated,
                    $"Hoàn tiền #{refund.RefundId} đã hoàn tất",
                    $"Số tiền {refund.Amount:N0}₫ cho đơn {refund.Payment.Order.OrderCode} đã được hoàn trả thành công.",
                    $"/orders/{refund.Payment.OrderId}",
                    cancellationToken: ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return await _refundRepository.GetDtoByIdAsync(refundId, cancellationToken)
            ?? throw new NotFoundException("Refund", refundId);
    }

    private long RequireCurrentUserId()
    {
        return _currentUser.UserId ?? throw BusinessException.Unauthorized();
    }
}
