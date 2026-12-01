using ECommerceWarehouse.Domain.Entities.Review;

namespace ECommerceWarehouse.Application.Contracts.Persistence;

public interface IShippingRateRepository
{
    Task<List<ShippingRate>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<ShippingRate?> GetByIdForUpdateAsync(int shippingRateId, CancellationToken cancellationToken = default);
}
