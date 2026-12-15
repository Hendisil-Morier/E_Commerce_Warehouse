using System.Linq.Expressions;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.DTOs.Common;
using ECommerceWarehouse.Application.DTOs.Order;
using ECommerceWarehouse.Domain.Constants;
using ECommerceWarehouse.Domain.Entities.Order;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Repositories;

public class RefundRepository : IRefundRepository
{
    private static readonly Expression<Func<Refund, RefundDto>> ToRefundDtoExpression = r => new RefundDto
    {
        RefundId = r.RefundId,
        PaymentId = r.PaymentId,
        OrderId = r.Payment.OrderId,
        OrderCode = r.Payment.Order.OrderCode,
        SellerOrderId = r.SellerOrderId,
        ReturnRequestId = r.ReturnRequestId,
        ReturnRequestCode = r.ReturnRequest != null ? r.ReturnRequest.RequestCode : null,
        PaymentAmount = r.Payment.Amount,
        TotalRefundedOnPayment = r.Payment.Refunds
            .Where(x => x.RefundStatus == RefundStatuses.Completed)
            .Sum(x => (decimal?)x.Amount) ?? 0m,
        Amount = r.Amount,
        Reason = r.Reason,
        RefundStatus = r.RefundStatus,
        ApprovedBy = r.ApprovedBy,
        ProcessedAt = r.ProcessedAt,
        CreatedAt = r.CreatedAt
    };

    private readonly ApplicationDbContext _context;

    public RefundRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<RefundDto>> GetPagedAsync(
        RefundQueryDto query,
        CancellationToken cancellationToken = default)
    {
        var baseQuery = _context.Refunds
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            baseQuery = baseQuery.Where(r => r.RefundStatus == query.Status);
        }

        var projected = baseQuery
            .OrderByDescending(r => r.CreatedAt)
            .Select(ToRefundDtoExpression);

        return await projected.ToPagedResultAsync(query, cancellationToken);
    }

    public async Task<Refund?> GetByIdWithDetailsAsync(
        long refundId,
        CancellationToken cancellationToken = default)
        => await _context.Refunds
            .Include(r => r.Payment)
                .ThenInclude(p => p.Order)
                    .ThenInclude(o => o.SellerOrders)
            .Include(r => r.ReturnRequest)
                .ThenInclude(rr => rr!.SellerOrder)
            .FirstOrDefaultAsync(r => r.RefundId == refundId, cancellationToken);

    public async Task<Refund?> GetByIdWithDetailsForUpdateAsync(
        long refundId,
        CancellationToken cancellationToken = default)
    {
        var refund = await _context.Refunds
            .FromSqlInterpolated($"SELECT * FROM Refunds WHERE RefundId = {refundId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (refund == null) return null;

        await _context.Entry(refund)
            .Reference(r => r.Payment)
            .Query()
            .Include(p => p.Order)
            .LoadAsync(cancellationToken);

        if (refund.ReturnRequestId.HasValue)
        {
            await _context.Entry(refund)
                .Reference(r => r.ReturnRequest)
                .Query()
                .Include(rr => rr!.SellerOrder)
                    .ThenInclude(so => so.Order)
                        .ThenInclude(o => o.SellerOrders)
                .Include(rr => rr!.SellerOrder)
                    .ThenInclude(so => so.Order)
                        .ThenInclude(o => o.Payments)
                .LoadAsync(cancellationToken);
        }

        return refund;
    }

    public async Task<RefundDto?> GetDtoByIdAsync(
        long refundId,
        CancellationToken cancellationToken = default)
        => await _context.Refunds
            .AsNoTracking()
            .Where(r => r.RefundId == refundId)
            .Select(ToRefundDtoExpression)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Payment?> GetPaymentForUpdateAsync(
        long paymentId,
        CancellationToken cancellationToken = default)
    {
        // Khóa dòng Payments bằng SELECT ... FOR UPDATE trong transaction hiện tại
        return await _context.Payments
            .FromSqlInterpolated($"SELECT * FROM Payments WHERE PaymentId = {paymentId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<decimal> GetTotalNonRejectedRefundsForPaymentAsync(
        long paymentId,
        CancellationToken cancellationToken = default)
        => await _context.Refunds
            .AsNoTracking()
            .Where(r => r.PaymentId == paymentId && r.RefundStatus != RefundStatuses.Rejected)
            .SumAsync(r => (decimal?)r.Amount, cancellationToken) ?? 0m;

    public async Task<decimal> GetTotalCompletedRefundsForPaymentAsync(
        long paymentId,
        long? excludeRefundId = null,
        CancellationToken cancellationToken = default)
        => await _context.Refunds
            .AsNoTracking()
            .Where(r =>
                r.PaymentId == paymentId &&
                r.RefundStatus == RefundStatuses.Completed &&
                (!excludeRefundId.HasValue || r.RefundId != excludeRefundId.Value))
            .SumAsync(r => (decimal?)r.Amount, cancellationToken) ?? 0m;

    public async Task<bool> IsSellerOrderFullyReturnedAsync(
        long sellerOrderId,
        long completingReturnRequestId,
        CancellationToken cancellationToken = default)
    {
        var totalOrderedQty = await _context.OrderItems
            .AsNoTracking()
            .Where(oi => oi.SellerOrderId == sellerOrderId)
            .SumAsync(oi => (int?)oi.Quantity, cancellationToken) ?? 0;

        if (totalOrderedQty <= 0) return false;

        var totalCompletedReturnedQty = await _context.ReturnRequestItems
            .AsNoTracking()
            .Where(ri =>
                ri.ReturnRequest.SellerOrderId == sellerOrderId &&
                (ri.ReturnRequest.Status == ReturnStatuses.Completed || ri.ReturnRequestId == completingReturnRequestId))
            .SumAsync(ri => (int?)ri.Quantity, cancellationToken) ?? 0;

        return totalCompletedReturnedQty >= totalOrderedQty;
    }

    public async Task<bool> ExistsForReturnRequestAsync(
        long returnRequestId,
        CancellationToken cancellationToken = default)
        => await _context.Refunds
            .AsNoTracking()
            .AnyAsync(r => r.ReturnRequestId == returnRequestId && r.RefundStatus != RefundStatuses.Rejected, cancellationToken);

    public async Task AddAsync(Refund refund, CancellationToken cancellationToken = default)
        => await _context.Refunds.AddAsync(refund, cancellationToken);
}
