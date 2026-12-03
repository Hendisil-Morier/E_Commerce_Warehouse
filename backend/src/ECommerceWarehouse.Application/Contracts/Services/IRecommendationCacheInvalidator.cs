namespace ECommerceWarehouse.Application.Contracts.Services;

/// <summary>
/// Quản lý phiên bản cache cá nhân hóa theo từng UserId và SessionId.
/// Cho phép vô hiệu hóa cache đúng 1 người dùng/phiên mà không ảnh hưởng toàn bộ cache hệ thống.
/// </summary>
public interface IRecommendationCacheInvalidator
{
    string GetUserVersion(long userId);
    string GetSessionVersion(string sessionId);
    void InvalidateUser(long userId);
    void InvalidateSession(string sessionId);
}
