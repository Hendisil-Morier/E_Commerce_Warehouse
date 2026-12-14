using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Domain.Exceptions;
using ECommerceWarehouse.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Services;

public class VnPayService : IVnPayService
{
    private readonly ApplicationDbContext _context;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly VnPayOptions _options;

    public VnPayService(
        ApplicationDbContext context,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        VnPayOptions options)
    {
        _context = context;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _options = options;
    }

    public async Task<VnPayCreateUrlResponseDto> CreatePaymentUrlAsync(
        long orderId,
        string clientIp,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.TmnCode) || string.IsNullOrWhiteSpace(_options.HashSecret))
        {
            throw new BusinessException(
                ErrorCodes.BusinessRuleViolation,
                "Cổng thanh toán VNPay Sandbox chưa được cấu hình (thiếu VnPay:TmnCode hoặc VnPay:HashSecret trong appsettings/UserSecrets).",
                503);
        }

        var customerId = _currentUser.UserId ?? throw BusinessException.Unauthorized();
        var nowUtc = DateTime.UtcNow;

        var order = await _context.Orders
            .Include(o => o.Payments)
            .FirstOrDefaultAsync(o => o.OrderId == orderId && o.CustomerId == customerId, cancellationToken)
            ?? throw new NotFoundException("Order", orderId);

        if (order.OrderStatus != OrderStatuses.PendingPayment)
        {
            throw new BusinessException(
                ErrorCodes.InvalidStatusTransition,
                $"Chỉ có thể tạo liên kết VNPay cho đơn ở trạng thái PendingPayment (hiện tại: '{order.OrderStatus}').",
                409);
        }

        if (order.ExpiresAt.HasValue && order.ExpiresAt.Value <= nowUtc)
        {
            throw BusinessException.OrderExpired("Đơn hàng đã hết hạn thanh toán, vui lòng đặt đơn mới.");
        }

        if (order.Payments.Any(p => p.PaymentStatus == PaymentStatuses.Paid))
        {
            throw new BusinessException(ErrorCodes.PaymentAlreadyProcessed, "Đơn hàng này đã được thanh toán.", 409);
        }

        // VNPay yêu cầu múi giờ GMT+7 (Asia/Ho_Chi_Minh)
        var vnNow = nowUtc.AddHours(7);
        var vnExpire = (order.ExpiresAt ?? nowUtc.AddMinutes(15)).AddHours(7);
        var vnpAmount = Convert.ToInt64(Math.Round(order.TotalAmount * 100m, MidpointRounding.AwayFromZero));

        var parameters = new Dictionary<string, string>
        {
            ["vnp_Version"] = _options.Version,
            ["vnp_Command"] = _options.Command,
            ["vnp_TmnCode"] = _options.TmnCode.Trim(),
            ["vnp_Amount"] = vnpAmount.ToString(),
            ["vnp_CreateDate"] = vnNow.ToString("yyyyMMddHHmmss"),
            ["vnp_CurrCode"] = _options.CurrCode,
            ["vnp_IpAddr"] = string.IsNullOrWhiteSpace(clientIp) ? "127.0.0.1" : clientIp,
            ["vnp_Locale"] = _options.Locale,
            ["vnp_OrderInfo"] = $"Thanh toan don hang {order.OrderCode}",
            ["vnp_OrderType"] = "other",
            ["vnp_ReturnUrl"] = _options.ReturnUrl,
            ["vnp_TxnRef"] = order.OrderCode,
            ["vnp_ExpireDate"] = vnExpire.ToString("yyyyMMddHHmmss"),
        };

        var signedQuery = VnPayCryptoHelper.BuildSignedQuery(parameters, _options.HashSecret.Trim());
        var paymentUrl = $"{_options.BaseUrl.TrimEnd('?')}?{signedQuery}";

        return new VnPayCreateUrlResponseDto
        {
            OrderId = order.OrderId,
            OrderCode = order.OrderCode,
            Amount = order.TotalAmount,
            PaymentUrl = paymentUrl
        };
    }

    public async Task<VnPayIpnResponseDto> HandleIpnAsync(
        IDictionary<string, string> queryParams,
        CancellationToken cancellationToken = default)
    {
        var result = await VerifyAndProcessCallbackAsync(queryParams, cancellationToken);
        return new VnPayIpnResponseDto
        {
            RspCode = result.IpnRspCode,
            Message = result.IpnMessage
        };
    }

    public async Task<VnPayReturnResultDto> HandleReturnAsync(
        IDictionary<string, string> queryParams,
        CancellationToken cancellationToken = default)
    {
        var result = await VerifyAndProcessCallbackAsync(queryParams, cancellationToken);
        return new VnPayReturnResultDto
        {
            Success = result.IsPaymentSuccess,
            SignatureValid = result.SignatureValid,
            ResponseCode = result.ResponseCode,
            Message = result.UserMessage,
            OrderId = result.OrderId,
            OrderCode = result.OrderCode,
            TransactionNo = result.TransactionNo,
            Amount = result.Amount
        };
    }

    private sealed record CallbackProcessingOutcome(
        bool SignatureValid,
        bool IsPaymentSuccess,
        string ResponseCode,
        string IpnRspCode,
        string IpnMessage,
        string UserMessage,
        long? OrderId,
        string? OrderCode,
        string? TransactionNo,
        decimal Amount);

    private async Task<CallbackProcessingOutcome> VerifyAndProcessCallbackAsync(
        IDictionary<string, string> queryParams,
        CancellationToken cancellationToken)
    {
        if (!VnPayCryptoHelper.VerifySignature(queryParams, _options.HashSecret.Trim()))
        {
            return new CallbackProcessingOutcome(
                SignatureValid: false,
                IsPaymentSuccess: false,
                ResponseCode: "97",
                IpnRspCode: "97",
                IpnMessage: "Invalid signature",
                UserMessage: "Chữ ký bảo mật VNPay không hợp lệ. Giao dịch bị từ chối.",
                OrderId: null,
                OrderCode: GetParam(queryParams, "vnp_TxnRef"),
                TransactionNo: GetParam(queryParams, "vnp_TransactionNo"),
                Amount: 0m);
        }

        var orderCode = GetParam(queryParams, "vnp_TxnRef");
        var rawAmount = GetParam(queryParams, "vnp_Amount");
        var responseCode = GetParam(queryParams, "vnp_ResponseCode") ?? "99";
        var txnStatus = GetParam(queryParams, "vnp_TransactionStatus") ?? responseCode;
        var transactionNo = GetParam(queryParams, "vnp_TransactionNo") ?? $"VNP-{orderCode}";

        if (string.IsNullOrWhiteSpace(orderCode) || !long.TryParse(rawAmount, out var vnpAmountScaled))
        {
            return new CallbackProcessingOutcome(true, false, responseCode, "99", "Invalid parameters", "Thiếu tham số giao dịch VNPay.", null, orderCode, transactionNo, 0m);
        }

        var callbackAmount = vnpAmountScaled / 100m;
        var isSuccessCode = responseCode == "00" && txnStatus == "00";

        CallbackProcessingOutcome outcome = null!;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var order = await _context.Orders
                .FromSqlInterpolated($"SELECT * FROM Orders WHERE OrderCode = {orderCode} FOR UPDATE")
                .FirstOrDefaultAsync(ct);

            if (order == null)
            {
                outcome = new CallbackProcessingOutcome(true, false, responseCode, "01", "Order not found", $"Không tìm thấy đơn hàng {orderCode}.", null, orderCode, transactionNo, callbackAmount);
                return;
            }

            await _context.Entry(order).Collection(o => o.Payments).LoadAsync(ct);

            if (Math.Abs(order.TotalAmount - callbackAmount) > 0.01m)
            {
                outcome = new CallbackProcessingOutcome(true, false, responseCode, "04", "Invalid amount", "Số tiền thanh toán VNPay không khớp với giá trị đơn hàng.", order.OrderId, order.OrderCode, transactionNo, callbackAmount);
                return;
            }

            // Idempotent: đơn đã được chốt Paid trước đó
            if (order.Payments.Any(p => p.PaymentStatus == PaymentStatuses.Paid))
            {
                outcome = new CallbackProcessingOutcome(true, true, "00", "02", "Order already confirmed", "Đơn hàng đã được xác nhận thanh toán thành công.", order.OrderId, order.OrderCode, transactionNo, callbackAmount);
                return;
            }

            if (order.OrderStatus == OrderStatuses.Cancelled || order.OrderStatus == OrderStatuses.Expired)
            {
                if (isSuccessCode)
                {
                    var lateNow = DateTime.UtcNow;
                    var latePayment = order.Payments
                        .OrderByDescending(p => p.CreatedAt)
                        .FirstOrDefault(p => p.PaymentMethod != PaymentMethods.COD);

                    if (latePayment == null)
                    {
                        latePayment = new Payment
                        {
                            OrderId = order.OrderId,
                            PaymentMethod = PaymentMethods.BankTransfer,
                            Amount = callbackAmount,
                            PaymentStatus = PaymentStatuses.Paid,
                            TransactionCode = transactionNo,
                            PaidAt = lateNow,
                            CreatedAt = lateNow
                        };
                        _context.Payments.Add(latePayment);
                        await _unitOfWork.SaveChangesAsync(ct);
                    }
                    else
                    {
                        latePayment.PaymentStatus = PaymentStatuses.Paid;
                        latePayment.TransactionCode = transactionNo;
                        latePayment.PaidAt = lateNow;
                        latePayment.UpdatedAt = lateNow;
                    }

                    var hasRefund = await _context.Refunds.AnyAsync(
                        r => r.PaymentId == latePayment.PaymentId && r.RefundStatus != RefundStatuses.Rejected,
                        ct);
                    if (!hasRefund && callbackAmount > 0m)
                    {
                        _context.Refunds.Add(new Refund
                        {
                            PaymentId = latePayment.PaymentId,
                            Amount = callbackAmount,
                            Reason = $"Hoàn tiền tự động do callback VNPay đến muộn khi đơn {order.OrderCode} đã {order.OrderStatus} (GD: {transactionNo})",
                            RefundStatus = RefundStatuses.Pending,
                            CreatedAt = lateNow
                        });
                    }

                    await _unitOfWork.SaveChangesAsync(ct);
                    outcome = new CallbackProcessingOutcome(true, false, responseCode, "00", "Late payment recorded for refund", $"Đơn hàng {order.OrderCode} đã {order.OrderStatus}. Hệ thống đã tự động tạo yêu cầu hoàn tiền cho giao dịch VNPay #{transactionNo}.", order.OrderId, order.OrderCode, transactionNo, callbackAmount);
                    return;
                }

                outcome = new CallbackProcessingOutcome(true, false, responseCode, "02", "Order already cancelled or expired", $"Đơn hàng {order.OrderCode} đã bị hủy hoặc hết hạn thanh toán.", order.OrderId, order.OrderCode, transactionNo, callbackAmount);
                return;
            }

            var now = DateTime.UtcNow;
            var payment = order.Payments
                .OrderByDescending(p => p.CreatedAt)
                .FirstOrDefault(p => p.PaymentStatus == PaymentStatuses.Pending);

            if (!isSuccessCode)
            {
                if (payment != null)
                {
                    payment.PaymentStatus = PaymentStatuses.Failed;
                    payment.TransactionCode = transactionNo;
                    payment.UpdatedAt = now;
                    await _unitOfWork.SaveChangesAsync(ct);
                }

                outcome = new CallbackProcessingOutcome(true, false, responseCode, "00", "Confirm Success", $"Thanh toán VNPay không thành công (mã lỗi: {responseCode}).", order.OrderId, order.OrderCode, transactionNo, callbackAmount);
                return;
            }

            if (payment == null)
            {
                payment = new Payment
                {
                    OrderId = order.OrderId,
                    PaymentMethod = PaymentMethods.BankTransfer,
                    Amount = order.TotalAmount,
                    PaymentStatus = PaymentStatuses.Paid,
                    TransactionCode = transactionNo,
                    PaidAt = now,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                await _context.Payments.AddAsync(payment, ct);
            }
            else
            {
                payment.PaymentStatus = PaymentStatuses.Paid;
                payment.TransactionCode = transactionNo;
                payment.PaidAt = now;
                payment.UpdatedAt = now;
            }

            if (order.OrderStatus == OrderStatuses.PendingPayment)
            {
                order.OrderStatus = OrderStatuses.Confirmed;
                order.ExpiresAt = null;
                order.UpdatedAt = now;

                await _context.OrderStatusHistories.AddAsync(new OrderStatusHistory
                {
                    OrderId = order.OrderId,
                    FromStatus = OrderStatuses.PendingPayment,
                    ToStatus = OrderStatuses.Confirmed,
                    Reason = $"Thanh toán VNPay thành công (Mã GD: {transactionNo})",
                    ChangedBy = null,
                    CreatedAt = now
                }, ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);

            outcome = new CallbackProcessingOutcome(
                SignatureValid: true,
                IsPaymentSuccess: true,
                ResponseCode: "00",
                IpnRspCode: "00",
                IpnMessage: "Confirm Success",
                UserMessage: $"Thanh toán đơn hàng {order.OrderCode} qua VNPay thành công!",
                OrderId: order.OrderId,
                OrderCode: order.OrderCode,
                TransactionNo: transactionNo,
                Amount: callbackAmount);
        }, cancellationToken);

        return outcome;
    }

    private static string? GetParam(IDictionary<string, string> queryParams, string key)
        => queryParams.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
}
