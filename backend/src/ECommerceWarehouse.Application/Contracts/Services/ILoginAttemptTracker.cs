namespace ECommerceWarehouse.Application.Contracts.Services;

/// <summary>
/// Theo dõi số lần đăng nhập thất bại liên tiếp theo tài khoản để chống brute-force mật khẩu (BUG-H14).
/// </summary>
public interface ILoginAttemptTracker
{
    bool IsLockedOut(string accountKey, out TimeSpan retryAfter);
    void RecordFailure(string accountKey);
    void Reset(string accountKey);
}
