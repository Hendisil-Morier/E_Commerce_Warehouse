using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Services;

public class SePayService : ISePayService
{
    private readonly ApplicationDbContext _context;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly SePayOptions _options;
    private readonly INotificationService? _notificationService;

    public SePayService(
        ApplicationDbContext context,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        SePayOptions options,
        INotificationService? notificationService = null)
    {
        _context = context;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _options = options;
        _notificationService = notificationService;
    }

    public async Task<SePayQrInfoResponseDto> GetOrderQrInfoAsync(
        long orderId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BankCode) || string.IsNullOrWhiteSpace(_options.AccountNumber))
        {
            throw new BusinessException(
                ErrorCodes.BusinessRuleViolation,
                "Cổng chuyển khoản VietQR (SePay) chưa được cấu hình (thiếu SePay:BankCode hoặc SePay:AccountNumber trong appsettings.Development.json / UserSecrets).",
                503);
        }

        var customerId = _currentUser.UserId ?? throw BusinessException.Unauthorized();
        var nowUtc = DateTime.UtcNow;

        var order = await _context.Orders
            .Include(o => o.Payments)
            .FirstOrDefaultAsync(o => o.OrderId == orderId && o.CustomerId == customerId, cancellationToken)
            ?? throw new NotFoundException("Order", orderId);

        var paidPayment = order.Payments
            .OrderByDescending(p => p.PaidAt ?? p.UpdatedAt)
            .FirstOrDefault(p => p.PaymentStatus == PaymentStatuses.Paid);

        var transferContent = SePayHelper.BuildTransferContent(order.OrderCode);
        var qrImageUrl = SePayHelper.BuildQrImageUrl(_options, order.TotalAmount, transferContent);

        if (paidPayment != null)
        {
            return new SePayQrInfoResponseDto
            {
                OrderId = order.OrderId,
                OrderCode = order.OrderCode,
                Amount = order.TotalAmount,
                BankCode = _options.BankCode.Trim(),
                AccountNumber = _options.AccountNumber.Trim(),
                AccountName = _options.AccountName.Trim(),
                TransferContent = transferContent,
                QrImageUrl = qrImageUrl,
                PaymentStatus = PaymentStatuses.Paid,
                OrderStatus = order.OrderStatus,
                IsPaid = true,
                ExpiresAt = order.ExpiresAt
            };
        }

        if (order.OrderStatus != OrderStatuses.PendingPayment)
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"Chỉ có thể tạo mã VietQR cho đơn ở trạng thái PendingPayment (hiện tại: '{order.OrderStatus}').",
                409);
        }

        if (order.ExpiresAt.HasValue && order.ExpiresAt.Value <= nowUtc)
        {
            throw BusinessException.OrderExpired("Đơn hàng đã hết hạn thanh toán, vui lòng đặt đơn mới.");
        }

        var latestPaymentStatus = order.Payments
            .OrderByDescending(p => p.CreatedAt)
            .Select(p => p.PaymentStatus)
            .FirstOrDefault() ?? PaymentStatuses.Pending;

        return new SePayQrInfoResponseDto
        {
            OrderId = order.OrderId,
            OrderCode = order.OrderCode,
            Amount = order.TotalAmount,
            BankCode = _options.BankCode.Trim(),
            AccountNumber = _options.AccountNumber.Trim(),
            AccountName = _options.AccountName.Trim(),
            TransferContent = transferContent,
            QrImageUrl = qrImageUrl,
            PaymentStatus = latestPaymentStatus,
            OrderStatus = order.OrderStatus,
            IsPaid = false,
            ExpiresAt = order.ExpiresAt
        };
    }

    public async Task<SePayWebhookResponseDto> HandleWebhookAsync(
        string? authorizationHeader,
        SePayWebhookPayloadDto payload,
        CancellationToken cancellationToken = default)
    {
        if (!SePayHelper.VerifyApiKey(authorizationHeader, _options.WebhookApiKey))
        {
            throw BusinessException.Unauthorized("SePay Webhook API Key không hợp lệ hoặc chưa được cấu hình.");
        }

        if (!string.Equals(payload.TransferType, "in", StringComparison.OrdinalIgnoreCase))
        {
            return new SePayWebhookResponseDto
            {
                Success = true,
                Message = "Ignored non-incoming transfer."
            };
        }

        if (payload.TransferAmount <= 0)
        {
            return new SePayWebhookResponseDto
            {
                Success = true,
                Message = "Ignored non-positive transfer amount."
            };
        }

        var configuredAcc = SePayHelper.NormalizeAccountNumber(_options.AccountNumber);
        if (!string.IsNullOrEmpty(configuredAcc))
        {
            var incomingAcc = SePayHelper.NormalizeAccountNumber(payload.AccountNumber);
            var incomingSubAcc = SePayHelper.NormalizeAccountNumber(payload.SubAccount);
            if (!string.IsNullOrEmpty(incomingAcc) &&
                incomingAcc != configuredAcc &&
                incomingSubAcc != configuredAcc)
            {
                return new SePayWebhookResponseDto
                {
                    Success = true,
                    Message = "Ignored transfer for a different bank account."
                };
            }
        }

        var normalizedToken = SePayHelper.ExtractNormalizedOrderToken(payload.Code, payload.Content);
        if (string.IsNullOrWhiteSpace(normalizedToken))
        {
            return new SePayWebhookResponseDto
            {
                Success = true,
                Message = "No order code found in transfer content."
            };
        }

        var rawTxnCode = payload.Id > 0
            ? $"SEPAY-{payload.Id}"
            : !string.IsNullOrWhiteSpace(payload.ReferenceCode)
                ? $"SEPAY-{payload.ReferenceCode.Trim()}"
                : $"SEPAY-{normalizedToken}";
        var transactionCode = rawTxnCode.Length > 100 ? rawTxnCode[..100] : rawTxnCode;

        SePayWebhookResponseDto response = null!;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var alreadyRecorded = await _context.Payments
                .AsNoTracking()
                .AnyAsync(
                    p => p.PaymentMethod == PaymentMethods.BankTransfer && p.TransactionCode == transactionCode,
                    ct);

            if (alreadyRecorded)
            {
                response = new SePayWebhookResponseDto
                {
                    Success = true,
                    Message = "Transaction already processed (idempotent)."
                };
                return;
            }

            Order? order = null;
            if (normalizedToken.Length == 23 &&
                normalizedToken.StartsWith("ORD", StringComparison.OrdinalIgnoreCase))
            {
                var canonicalOrderCode = $"ORD-{normalizedToken.Substring(3, 14)}-{normalizedToken.Substring(17, 6)}";
                order = await _context.Orders
                    .FromSqlInterpolated($"SELECT * FROM Orders WHERE OrderCode = {canonicalOrderCode} FOR UPDATE")
                    .FirstOrDefaultAsync(ct);
            }

            if (order == null)
            {
                // Fallback cho mã đơn tùy biến (không khóa toàn bảng): tra cứu OrderId chỉ đọc trước, rồi mới FOR UPDATE theo khóa chính
                var matchedOrderId = await _context.Orders
                    .AsNoTracking()
                    .Where(o => o.OrderCode.Replace("-", "") == normalizedToken)
                    .Select(o => (long?)o.OrderId)
                    .FirstOrDefaultAsync(ct);

                if (matchedOrderId.HasValue)
                {
                    order = await _context.Orders
                        .FromSqlInterpolated($"SELECT * FROM Orders WHERE OrderId = {matchedOrderId.Value} FOR UPDATE")
                        .FirstOrDefaultAsync(ct);
                }
            }

            if (order == null)
            {
                response = new SePayWebhookResponseDto
                {
                    Success = true,
                    Message = $"No matching order found for token '{normalizedToken}'."
                };
                return;
            }

            await _context.Entry(order).Collection(o => o.Payments).LoadAsync(ct);

            if (order.Payments.Any(p => p.PaymentStatus == PaymentStatuses.Paid))
            {
                response = new SePayWebhookResponseDto
                {
                    Success = true,
                    Message = "Order is already paid.",
                    OrderId = order.OrderId,
                    OrderCode = order.OrderCode
                };
                return;
            }

            if (order.OrderStatus == OrderStatuses.Cancelled || order.OrderStatus == OrderStatuses.Expired)
            {
                if (payload.TransferAmount > 0m)
                {
                    var lateNow = DateTime.UtcNow;
                    var lateTxCode = string.IsNullOrWhiteSpace(payload.ReferenceCode)
                        ? $"SEPAY-{payload.Id}"
                        : payload.ReferenceCode.Trim();

                    var latePayment = order.Payments
                        .OrderByDescending(p => p.CreatedAt)
                        .FirstOrDefault(p => p.PaymentMethod != PaymentMethods.COD);

                    if (latePayment == null)
                    {
                        latePayment = new Payment
                        {
                            OrderId = order.OrderId,
                            PaymentMethod = PaymentMethods.BankTransfer,
                            Amount = payload.TransferAmount,
                            PaymentStatus = PaymentStatuses.Paid,
                            TransactionCode = lateTxCode,
                            PaidAt = lateNow,
                            CreatedAt = lateNow
                        };
                        _context.Payments.Add(latePayment);
                        await _unitOfWork.SaveChangesAsync(ct);
                    }
                    else
                    {
                        latePayment.PaymentStatus = PaymentStatuses.Paid;
                        latePayment.TransactionCode = lateTxCode;
                        latePayment.PaidAt = lateNow;
                        latePayment.UpdatedAt = lateNow;
                    }

                    var hasRefund = await _context.Refunds.AnyAsync(
                        r => r.PaymentId == latePayment.PaymentId && r.RefundStatus != RefundStatuses.Rejected,
                        ct);
                    if (!hasRefund)
                    {
                        _context.Refunds.Add(new Refund
                        {
                            PaymentId = latePayment.PaymentId,
                            Amount = payload.TransferAmount,
                            Reason = $"Hoàn tiền tự động do chuyển khoản SePay đến muộn khi đơn {order.OrderCode} đã {order.OrderStatus} (GD: {lateTxCode})",
                            RefundStatus = RefundStatuses.Pending,
                            CreatedAt = lateNow
                        });

                        if (_notificationService != null)
                        {
                            await _notificationService.CreateForRolesAsync(
                                [RoleNames.Admin],
                                NotificationTypes.AdminRefundPending,
                                $"Chuyển khoản SePay đến muộn cho đơn {order.OrderCode}",
                                $"Đơn đã {order.OrderStatus} nhưng nhận được {payload.TransferAmount:N0}₫ (GD: {lateTxCode}). Hệ thống đã tự tạo yêu cầu hoàn tiền chờ Admin duyệt.",
                                "/admin/refunds",
                                ct);
                        }
                    }

                    await _unitOfWork.SaveChangesAsync(ct);
                }

                response = new SePayWebhookResponseDto
                {
                    Success = true,
                    Message = $"Order {order.OrderCode} is {order.OrderStatus}; recorded late payment and created pending refund.",
                    OrderId = order.OrderId,
                    OrderCode = order.OrderCode
                };
                return;
            }

            var requiredAmount = Math.Round(order.TotalAmount, 0, MidpointRounding.AwayFromZero);
            if (payload.TransferAmount < requiredAmount)
            {
                response = new SePayWebhookResponseDto
                {
                    Success = true,
                    Message = $"Insufficient transfer amount ({payload.TransferAmount:N0} < {requiredAmount:N0}) for order {order.OrderCode}.",
                    OrderId = order.OrderId,
                    OrderCode = order.OrderCode
                };
                return;
            }

            var now = DateTime.UtcNow;
            var payment = order.Payments
                .OrderByDescending(p => p.CreatedAt)
                .FirstOrDefault(p => p.PaymentStatus == PaymentStatuses.Pending);

            if (payment == null)
            {
                payment = new Payment
                {
                    OrderId = order.OrderId,
                    PaymentMethod = PaymentMethods.BankTransfer,
                    Amount = order.TotalAmount,
                    PaymentStatus = PaymentStatuses.Paid,
                    TransactionCode = transactionCode,
                    PaidAt = now,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                await _context.Payments.AddAsync(payment, ct);
            }
            else
            {
                payment.PaymentMethod = PaymentMethods.BankTransfer;
                payment.Amount = order.TotalAmount;
                payment.PaymentStatus = PaymentStatuses.Paid;
                payment.TransactionCode = transactionCode;
                payment.PaidAt = now;
                payment.UpdatedAt = now;
            }

            if (order.OrderStatus == OrderStatuses.PendingPayment)
            {
                order.OrderStatus = OrderStatuses.Confirmed;
                order.ExpiresAt = null;
                order.UpdatedAt = now;

                var gatewayLabel = string.IsNullOrWhiteSpace(payload.Gateway) ? "Bank" : payload.Gateway.Trim();
                var refSuffix = string.IsNullOrWhiteSpace(payload.ReferenceCode)
                    ? string.Empty
                    : $", Ref: {payload.ReferenceCode.Trim()}";

                await _context.OrderStatusHistories.AddAsync(new OrderStatusHistory
                {
                    OrderId = order.OrderId,
                    FromStatus = OrderStatuses.PendingPayment,
                    ToStatus = OrderStatuses.Confirmed,
                    Reason = $"Nhận chuyển khoản VietQR/SePay thành công ({gatewayLabel}, Mã GD: {transactionCode}{refSuffix}, Số tiền: {payload.TransferAmount:N0} VND)",
                    ChangedBy = null,
                    CreatedAt = now
                }, ct);

                if (_notificationService != null)
                {
                    await _context.Entry(order)
                        .Collection(o => o.SellerOrders)
                        .Query()
                        .Include(so => so.Seller)
                        .LoadAsync(ct);

                    await _notificationService.CreateForUserAsync(
                        order.CustomerId,
                        NotificationTypes.OrderConfirmed,
                        $"Thanh toán đơn hàng {order.OrderCode} thành công",
                        $"Hệ thống đã nhận chuyển khoản VietQR/SePay ({payload.TransferAmount:N0} VND). Đơn hàng đang chờ người bán xác nhận.",
                        $"/orders/{order.OrderId}",
                        sendCustomerEmailIfImportant: true,
                        ct);

                    var sellerUserIds = order.SellerOrders
                        .Where(so => so.Seller != null)
                        .Select(so => so.Seller.UserId)
                        .Distinct();
                    foreach (var sellerUserId in sellerUserIds)
                    {
                        await _notificationService.CreateForUserAsync(
                            sellerUserId,
                            NotificationTypes.SellerNewOrder,
                            $"Đơn hàng mới {order.OrderCode} (đã thanh toán)",
                            "Khách hàng đã hoàn tất chuyển khoản VietQR/SePay cho đơn hàng mới, vui lòng kiểm tra và xác nhận.",
                            "/seller/orders",
                            cancellationToken: ct);
                    }
                }
            }

            await _unitOfWork.SaveChangesAsync(ct);

            response = new SePayWebhookResponseDto
            {
                Success = true,
                Message = $"Order {order.OrderCode} confirmed via SePay webhook.",
                OrderId = order.OrderId,
                OrderCode = order.OrderCode
            };
        }, cancellationToken);

        return response;
    }
}
