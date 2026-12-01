using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.Repositories;

public class ShippingRateRepository : IShippingRateRepository
{
    private readonly ApplicationDbContext _context;

    public ShippingRateRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public Task<List<ShippingRate>> GetAllAsync(CancellationToken cancellationToken = default)
        => _context.ShippingRates
            .AsNoTracking()
            .OrderBy(r => r.ShippingRateId)
            .ToListAsync(cancellationToken);

    public Task<ShippingRate?> GetByIdForUpdateAsync(int shippingRateId, CancellationToken cancellationToken = default)
        => _context.ShippingRates.FirstOrDefaultAsync(r => r.ShippingRateId == shippingRateId, cancellationToken);
}
