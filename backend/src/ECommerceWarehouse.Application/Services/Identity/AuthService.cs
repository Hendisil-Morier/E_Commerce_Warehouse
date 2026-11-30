using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.DTOs.Identity;
using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Entities.Seller;
using ECommerceWarehouse.Domain.Enums;
using ECommerceWarehouse.Domain.Exceptions;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace ECommerceWarehouse.Application.Services;

public class AuthService : IAuthService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IConfiguration _configuration;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly IValidator<RefreshTokenRequestDto> _refreshTokenValidator;
    private readonly IRefreshTokenRepository? _refreshTokenRepository;
    private readonly ILoginAttemptTracker _loginAttemptTracker;

    public AuthService(
        IUnitOfWork unitOfWork,
        IConfiguration configuration,
        IValidator<RefreshTokenRequestDto> refreshTokenValidator,
        IRefreshTokenRepository? refreshTokenRepository = null,
        ILoginAttemptTracker? loginAttemptTracker = null)
    {
        _unitOfWork = unitOfWork;
        _configuration = configuration;
        _refreshTokenValidator = refreshTokenValidator;
        _refreshTokenRepository = refreshTokenRepository;
        _loginAttemptTracker = loginAttemptTracker ?? new InMemoryLoginAttemptTracker();
        _passwordHasher = new PasswordHasher<User>();
    }

    /// <summary>
    /// Băm SHA-256 chuỗi refresh token thô trước khi lưu/tra cứu cột RefreshTokens.TokenHash.
    /// </summary>
    public static string ComputeTokenHash(string rawToken)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))).ToLowerInvariant();

    public async Task<AuthResponseDto> RegisterAsync(RegisterRequestDto model, string ipAddress)
    {
        // 0. Kiểm tra Họ tên & Mật khẩu bắt buộc
        if (string.IsNullOrWhiteSpace(model.FullName))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Vui lòng nhập họ và tên.", 400);
        }

        var cleanFullName = model.FullName.Trim();
        if (cleanFullName.Length > 150)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Họ và tên không được vượt quá 150 ký tự.", 400);
        }

        if (string.IsNullOrWhiteSpace(model.Password))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Vui lòng nhập mật khẩu.", 400);
        }

        if (model.Password.Length < 6 || model.Password.Length > 128)
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Mật khẩu phải có từ 6 đến 128 ký tự.", 400);
        }

        // 1. Kiểm tra định dạng Email hợp lệ (không ép cứng @gmail.com)
        if (string.IsNullOrWhiteSpace(model.Email) ||
            !Regex.IsMatch(model.Email.Trim(), @"^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}$"))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Vui lòng nhập địa chỉ email hợp lệ.", 400);
        }

        // 2. Kiểm tra số điện thoại (bắt buộc đúng 10 chữ số và các đầu số nhà mạng VN quy định)
        if (string.IsNullOrWhiteSpace(model.PhoneNumber))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Vui lòng nhập số điện thoại liên hệ.", 400);
        }

        var cleanPhone = model.PhoneNumber.Trim().Replace(" ", "").Replace("-", "").Replace(".", "");
        if (!Regex.IsMatch(cleanPhone, @"^(03[2-9]|05[2689]|07[06-9]|08[1-689]|09[0-46-9])\d{7}$"))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Số điện thoại không hợp lệ. Số điện thoại phải gồm đúng 10 chữ số và thuộc các đầu số nhà mạng VN.", 400);
        }

        // 3. Kiểm tra email đã tồn tại chưa
        var cleanEmail = model.Email.Trim().ToLower();
        var existingUsers = await _unitOfWork.Repository<User>().FindAsync(u => u.Email == cleanEmail);
        if (existingUsers.Any())
        {
            throw new BusinessException(ErrorCodes.EmailAlreadyExists, "Email này đã được sử dụng.", 409);
        }

        // 4. Kiểm tra tên đăng nhập (Username) nếu có nhập
        if (!string.IsNullOrWhiteSpace(model.Username))
        {
            var cleanUsername = model.Username.Trim();
            var existingUsername = await _unitOfWork.Repository<User>().FindAsync(u => u.Username == cleanUsername);
            if (existingUsername.Any())
            {
                throw new BusinessException(ErrorCodes.UsernameAlreadyExists, "Tên đăng nhập này đã có người sử dụng. Vui lòng chọn tên khác!", 409);
            }
        }

        var user = new User
        {
            FullName = cleanFullName,
            Email = cleanEmail,
            Username = !string.IsNullOrWhiteSpace(model.Username) ? model.Username.Trim() : null,
            PhoneNumber = cleanPhone,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        // Mã hóa mật khẩu an toàn
        user.PasswordHash = _passwordHasher.HashPassword(user, model.Password);

        var roles = await _unitOfWork.Repository<Role>().GetAllAsync();
        var customerRole = roles.FirstOrDefault(r => r.RoleName == "Customer");

        var userRolesList = new List<string>();
        string accessToken = string.Empty;
        string rawRefreshToken = string.Empty;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _unitOfWork.Repository<User>().AddAsync(user);
            await _unitOfWork.SaveChangesAsync(ct);

            // Gán Role mặc định (Customer)
            if (customerRole != null)
            {
                await _unitOfWork.Repository<UserRole>().AddAsync(new UserRole
                {
                    UserId = user.UserId,
                    RoleId = customerRole.RoleId,
                    AssignedAt = DateTime.UtcNow
                });
                userRolesList.Add("Customer");
            }

            // Nếu người dùng đăng ký dạng Seller -> Tạo hồ sơ Seller chờ duyệt (Pending)
            if (string.Equals(model.AccountType, "seller", StringComparison.OrdinalIgnoreCase))
            {
                var seller = new Seller
                {
                    UserId = user.UserId,
                    BusinessName = !string.IsNullOrWhiteSpace(model.ShopName) ? model.ShopName.Trim() : cleanFullName,
                    Status = SellerStatus.Pending,
                    CommissionRate = 5.00m,
                    CreatedAt = DateTime.UtcNow
                };
                await _unitOfWork.Repository<Seller>().AddAsync(seller);
                userRolesList.Add("SellerPending");
            }

            // Tạo JWT & Refresh Token (chỉ lưu SHA-256 hash vào DB, trả raw token về client)
            accessToken = GenerateJwtToken(user, userRolesList);
            var generated = GenerateRefreshToken(ipAddress, user.UserId);
            rawRefreshToken = generated.RawToken;

            await _unitOfWork.Repository<RefreshToken>().AddAsync(generated.Entity);
            await _unitOfWork.SaveChangesAsync(ct);
        });

        var primaryRole = userRolesList.FirstOrDefault() ?? "Customer";
        return BuildAuthResponse(user, primaryRole, userRolesList, accessToken, rawRefreshToken);
    }

    public async Task<AuthResponseDto> LoginAsync(LoginRequestDto model, string ipAddress)
    {
        if (string.IsNullOrWhiteSpace(model.Email) || string.IsNullOrEmpty(model.Password))
        {
            throw new BusinessException(ErrorCodes.ValidationError, "Vui lòng nhập email/tên đăng nhập và mật khẩu.", 400);
        }

        var identifier = model.Email.Trim();
        var lockKey = $"login:{identifier.ToLowerInvariant()}";

        if (_loginAttemptTracker.IsLockedOut(lockKey, out var retryAfter))
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            throw new BusinessException(
                ErrorCodes.AccountLocked,
                $"Tài khoản tạm thời bị khóa do nhập sai mật khẩu quá nhiều lần. Vui lòng thử lại sau {seconds} giây.",
                429);
        }

        // Cho phép đăng nhập bằng cả Email hoặc Tên đăng nhập (Username)
        var users = await _unitOfWork.Repository<User>().FindAsync(u =>
            u.Email == identifier || (u.Username != null && u.Username == identifier));
        var user = users.FirstOrDefault();

        if (user == null)
        {
            _loginAttemptTracker.RecordFailure(lockKey);
            throw new BusinessException(ErrorCodes.InvalidCredentials, "Email hoặc mật khẩu không chính xác.", 401);
        }

        var userLockKey = $"login:u:{user.UserId}";
        if (_loginAttemptTracker.IsLockedOut(userLockKey, out var userRetryAfter))
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(userRetryAfter.TotalSeconds));
            throw new BusinessException(
                ErrorCodes.AccountLocked,
                $"Tài khoản tạm thời bị khóa do nhập sai mật khẩu quá nhiều lần. Vui lòng thử lại sau {seconds} giây.",
                429);
        }

        var result = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, model.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            _loginAttemptTracker.RecordFailure(lockKey);
            _loginAttemptTracker.RecordFailure(userLockKey);
            throw new BusinessException(ErrorCodes.InvalidCredentials, "Email hoặc mật khẩu không chính xác.", 401);
        }

        if (!user.IsActive)
        {
            throw new BusinessException(ErrorCodes.AccountLocked, "Tài khoản của bạn đã bị khóa. Vui lòng liên hệ quản trị viên.", 403);
        }

        _loginAttemptTracker.Reset(lockKey);
        _loginAttemptTracker.Reset(userLockKey);

        var roleNames = await GetUserRolesAsync(user.UserId);
        var primaryRole = DeterminePrimaryRole(roleNames);

        var accessToken = GenerateJwtToken(user, roleNames);
        var generated = GenerateRefreshToken(ipAddress, user.UserId);

        await _unitOfWork.Repository<RefreshToken>().AddAsync(generated.Entity);
        await _unitOfWork.SaveChangesAsync();

        return BuildAuthResponse(user, primaryRole, roleNames, accessToken, generated.RawToken);
    }

    public async Task<AuthResponseDto> RefreshTokenAsync(
        RefreshTokenRequestDto model,
        string ipAddress,
        CancellationToken cancellationToken = default)
    {
        await _refreshTokenValidator.ValidateAndThrowAsync(model, cancellationToken);

        var incomingToken = model.RefreshToken.Trim();
        var incomingHash = ComputeTokenHash(incomingToken);
        var utcNow = DateTime.UtcNow;

        bool replayDetected = false;
        AuthResponseDto? response = null;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var existingToken = _refreshTokenRepository != null
                ? await _refreshTokenRepository.GetByTokenHashForUpdateAsync(incomingHash, ct)
                : (await _unitOfWork.Repository<RefreshToken>().FindAsync(rt => rt.TokenHash == incomingHash)).FirstOrDefault();

            if (existingToken == null)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidRefreshToken,
                    "Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.",
                    401);
            }

            if (existingToken.RevokedAt != null)
            {
                // Phát hiện replay token đã thu hồi -> lập tức thu hồi toàn bộ phiên đang hoạt động của user và commit!
                if (_refreshTokenRepository != null)
                {
                    await _refreshTokenRepository.RevokeAllActiveForUserAsync(existingToken.UserId, utcNow, ct);
                }
                else
                {
                    var activeUserTokens = await _unitOfWork.Repository<RefreshToken>()
                        .FindAsync(rt => rt.UserId == existingToken.UserId && rt.RevokedAt == null);
                    foreach (var activeToken in activeUserTokens)
                    {
                        activeToken.RevokedAt = utcNow;
                        _unitOfWork.Repository<RefreshToken>().Update(activeToken);
                    }
                }

                await _unitOfWork.SaveChangesAsync(ct);
                replayDetected = true;
                return;
            }

            if (existingToken.ExpiresAt <= utcNow)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidRefreshToken,
                    "Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.",
                    401);
            }

            var user = await _unitOfWork.Repository<User>().GetByIdAsync(existingToken.UserId);
            if (user == null)
            {
                throw new BusinessException(
                    ErrorCodes.InvalidRefreshToken,
                    "Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.",
                    401);
            }

            if (!user.IsActive)
            {
                throw new BusinessException(
                    ErrorCodes.AccountLocked,
                    "Tài khoản của bạn đang bị khóa.",
                    403);
            }

            // Tải lại danh sách Role mới nhất từ UserRoles (ví dụ ngay sau khi Customer được duyệt thành Seller)
            var roleNames = await GetUserRolesAsync(user.UserId);
            var primaryRole = DeterminePrimaryRole(roleNames);

            var accessToken = GenerateJwtToken(user, roleNames);
            var generated = GenerateRefreshToken(ipAddress, user.UserId);

            existingToken.RevokedAt = utcNow;
            existingToken.ReplacedByHash = generated.Entity.TokenHash;

            _unitOfWork.Repository<RefreshToken>().Update(existingToken);
            await _unitOfWork.Repository<RefreshToken>().AddAsync(generated.Entity);
            await _unitOfWork.SaveChangesAsync(ct);

            response = BuildAuthResponse(user, primaryRole, roleNames, accessToken, generated.RawToken);
        }, cancellationToken);

        if (replayDetected || response == null)
        {
            throw new BusinessException(
                ErrorCodes.InvalidRefreshToken,
                "Phát hiện phiên đăng nhập bất thường, toàn bộ phiên đã bị thu hồi. Vui lòng đăng nhập lại.",
                401);
        }

        return response;
    }

    public async Task LogoutAsync(LogoutRequestDto model, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(model?.RefreshToken))
        {
            return;
        }

        var incomingHash = ComputeTokenHash(model.RefreshToken.Trim());
        var matchingTokens = await _unitOfWork.Repository<RefreshToken>()
            .FindAsync(rt => rt.TokenHash == incomingHash);
        var existingToken = matchingTokens.FirstOrDefault();

        if (existingToken != null && existingToken.RevokedAt == null)
        {
            existingToken.RevokedAt = DateTime.UtcNow;
            _unitOfWork.Repository<RefreshToken>().Update(existingToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task<List<string>> GetUserRolesAsync(long userId)
    {
        var userRoles = await _unitOfWork.Repository<UserRole>().FindAsync(ur => ur.UserId == userId);
        var allRoles = await _unitOfWork.Repository<Role>().GetAllAsync();

        var roleNames = (from ur in userRoles
                         join r in allRoles on ur.RoleId equals r.RoleId
                         select r.RoleName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!roleNames.Any())
        {
            roleNames.Add("Customer");
        }

        return roleNames;
    }

    private static string DeterminePrimaryRole(IReadOnlyCollection<string> roleNames)
    {
        if (roleNames.Contains("Admin")) return "Admin";
        if (roleNames.Contains("WarehouseManager")) return "WarehouseManager";
        if (roleNames.Contains("WarehouseStaff")) return "WarehouseStaff";
        if (roleNames.Contains("Seller")) return "Seller";
        return roleNames.FirstOrDefault() ?? "Customer";
    }

    private static AuthResponseDto BuildAuthResponse(
        User user,
        string primaryRole,
        List<string> roleNames,
        string accessToken,
        string refreshToken)
    {
        return new AuthResponseDto
        {
            UserId = user.UserId,
            Username = user.Username,
            FullName = user.FullName,
            Email = user.Email,
            Role = primaryRole,
            Roles = roleNames,
            AccessToken = accessToken,
            RefreshToken = refreshToken
        };
    }

    private string GenerateJwtToken(User user, IEnumerable<string> roles)
    {
        var jwtSettings = _configuration.GetSection("JwtSettings");
        var secretKey = jwtSettings["Secret"];
        if (string.IsNullOrWhiteSpace(secretKey) || Encoding.UTF8.GetByteCount(secretKey) < 32)
        {
            throw new InvalidOperationException("JwtSettings:Secret phải được cấu hình và có tối thiểu 32 bytes (UTF-8).");
        }
        var key = Encoding.UTF8.GetBytes(secretKey);

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.FullName)
        };

        if (!string.IsNullOrEmpty(user.Username))
        {
            claims.Add(new Claim("username", user.Username));
        }

        foreach (var role in roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var now = DateTime.UtcNow;
        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(double.Parse(jwtSettings["AccessTokenExpirationMinutes"] ?? "60")),
            Issuer = jwtSettings["Issuer"],
            Audience = jwtSettings["Audience"],
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        var token = tokenHandler.CreateToken(tokenDescriptor);
        return tokenHandler.WriteToken(token);
    }

    private (string RawToken, RefreshToken Entity) GenerateRefreshToken(string ipAddress, long userId)
    {
        var randomNumber = new byte[32];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(randomNumber);
        var rawToken = Convert.ToHexString(randomNumber).ToLowerInvariant();
        var tokenHash = ComputeTokenHash(rawToken);

        var entity = new RefreshToken
        {
            UserId = userId,
            TokenHash = tokenHash,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            CreatedAt = DateTime.UtcNow,
            CreatedByIp = ipAddress
        };
        return (rawToken, entity);
    }
}
