using ECommerceWarehouse.Domain.Entities.Identity;

namespace ECommerceWarehouse.Application.Contracts.Persistence;

public interface IRefreshTokenRepository
{
    /// <summary>
    /// Khóa dòng RefreshToken bằng SELECT ... FOR UPDATE (trong transaction) để chống race condition khi xoay vòng.
    /// </summary>
    Task<RefreshToken?> GetByTokenHashForUpdateAsync(string tokenHash, CancellationToken cancellationToken = default);

    /// <summary>
    /// Thu hồi toàn bộ RefreshToken còn hiệu lực của người dùng (dùng khi phát hiện replay token).
    /// </summary>
    Task RevokeAllActiveForUserAsync(long userId, DateTime revokedAtUtc, CancellationToken cancellationToken = default);
}
