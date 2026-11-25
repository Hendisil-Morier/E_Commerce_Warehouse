// Xử lý tạo, đọc và ký cấu trúc JWT token theo chuẩn RFC 7519.
using System.IdentityModel.Tokens.Jwt;
// Cung cấp các loại Claim chuẩn định danh danh tính và vai trò người dùng trong ClaimsPrincipal.
using System.Security.Claims;
// Cung cấp thuật toán mật mã học bảo mật bao gồm băm SHA-256 và sinh số ngẫu nhiên an toàn (CSPRNG).
using System.Security.Cryptography;
// Cung cấp cơ chế mã hóa và giải mã chuỗi ký tự UTF-8 cho các thuật toán băm và JWT.
using System.Text;
// Cung cấp biểu thức chính quy (Regex) để kiểm tra tính hợp lệ của định dạng Email và số điện thoại.
using System.Text.RegularExpressions;
// Hợp đồng kho lưu trữ đơn vị công việc (Unit of Work) cho tầng dữ liệu.
using ECommerceWarehouse.Application.Contracts.Persistence;
// Các đối tượng truyền dữ liệu (DTO) phục vụ đăng ký, đăng nhập và phản hồi xác thực.
using ECommerceWarehouse.Application.DTOs.Identity;
// Các thực thể miền định danh bao gồm User, Role, UserRole và RefreshToken.
using ECommerceWarehouse.Domain.Entities.Identity;
// Thực thể người bán hàng trong hệ sinh thái thương mại điện tử.
using ECommerceWarehouse.Domain.Entities.Seller;
// Định nghĩa kiểu liệt kê trạng thái phê duyệt của tài khoản người bán.
using ECommerceWarehouse.Domain.Enums;
// Định nghĩa các lớp ngoại lệ nghiệp vụ và mã lỗi chuẩn hóa toàn hệ thống.
using ECommerceWarehouse.Domain.Exceptions;
// Thư viện FluentValidation quản lý kiểm tra tính hợp lệ của dữ liệu đầu vào.
using FluentValidation;
// Cung cấp đối tượng ValidationFailure đại diện cho từng lỗi vi phạm trường dữ liệu từ FluentValidation.
using ValidationFailure = FluentValidation.Results.ValidationFailure;
// Cung cấp thuật toán băm mật khẩu chuẩn PBKDF2 của ASP.NET Core Identity.
using Microsoft.AspNetCore.Identity;
// Giao diện truy xuất cấu hình hệ thống từ appsettings hoặc biến môi trường.
using Microsoft.Extensions.Configuration;
// Cung cấp các khóa ký đối xứng và tham số bảo mật cho JWT token.
using Microsoft.IdentityModel.Tokens;

namespace ECommerceWarehouse.Application.Services;

/// <summary>
/// Dịch vụ nghiệp vụ xác thực người dùng, quản lý chu kỳ sống của tài khoản, JWT Access Token và Refresh Token bảo mật.
/// Hỗ trợ băm mật khẩu chuẩn PBKDF2, băm Refresh Token bằng SHA-256 và luân chuyển token chống tấn công Replay.
/// </summary>
public class AuthService : IAuthService
{
    /// <summary>
    /// Đơn vị công việc quản lý giao dịch và repository dữ liệu.
    /// </summary>
    private readonly IUnitOfWork _unitOfWork;

    /// <summary>
    /// Cấu hình hệ thống để đọc JWT secret key, thời gian sống của token.
    /// </summary>
    private readonly IConfiguration _configuration;

    /// <summary>
    /// Thuật toán băm mật khẩu người dùng theo chuẩn ASP.NET Core Identity.
    /// </summary>
    private readonly IPasswordHasher<User> _passwordHasher;

    /// <summary>
    /// Validator kiểm tra tính hợp lệ của yêu cầu làm mới phiên đăng nhập.
    /// </summary>
    private readonly IValidator<RefreshTokenRequestDto> _refreshTokenValidator;

    /// <summary>
    /// Khởi tạo dịch vụ xác thực với các phụ thuộc cần thiết.
    /// </summary>
    /// <param name="unitOfWork">Đơn vị công việc tương tác cơ sở dữ liệu.</param>
    /// <param name="configuration">Cấu hình chứa tham số JWT.</param>
    /// <param name="refreshTokenValidator">Validator kiểm tra refresh token.</param>
    public AuthService(
        IUnitOfWork unitOfWork,
        IConfiguration configuration,
        IValidator<RefreshTokenRequestDto> refreshTokenValidator)
    {
        _unitOfWork = unitOfWork;
        _configuration = configuration;
        _refreshTokenValidator = refreshTokenValidator;
        _passwordHasher = new PasswordHasher<User>();
    }

    /// <summary>
    /// Băm chuỗi refresh token bằng thuật toán mã hóa SHA-256 để lưu trữ an toàn trong cơ sở dữ liệu, tránh lộ token gốc khi bị lộ DB.
    /// </summary>
    /// <param name="token">Chuỗi token thô cần được băm.</param>
    /// <returns>Chuỗi biểu diễn hexa 64 ký tự của mã băm SHA-256.</returns>
    public static string HashToken(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes);
    }

    /// <summary>
    /// Đăng ký tài khoản người dùng mới, kiểm tra trùng lặp email và username, phân vai trò mặc định và tạo token ban đầu.
    /// </summary>
    /// <param name="model">Dữ liệu yêu cầu đăng ký gồm email, số điện thoại, họ tên, mật khẩu, tên shop nếu là Seller.</param>
    /// <param name="ipAddress">Địa chỉ IP client phục vụ truy vết kiểm toán.</param>
    /// <returns>Dữ liệu phản hồi xác thực chứa thông tin tài khoản, JWT Access Token và Refresh Token thô.</returns>
    /// <exception cref="ValidationException">Quăng ra khi định dạng email hoặc số điện thoại không hợp lệ (HTTP 400).</exception>
    /// <exception cref="BusinessException">Quăng ra khi email hoặc username đã tồn tại trong hệ thống (HTTP 409 Conflict).</exception>
    public async Task<AuthResponseDto> RegisterAsync(RegisterRequestDto model, string ipAddress)
    {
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
        var cleanEmail = model.Email.Trim().ToLowerInvariant();
        var existingUsers = await _unitOfWork.Repository<User>().FindAsync(u => u.Email == cleanEmail);
        if (existingUsers.Any())
        {
            throw new BusinessException(ErrorCodes.DuplicateEmail, "Email này đã được sử dụng.", 409);
        }

        // 4. Kiểm tra tên đăng nhập (Username) nếu có nhập
        if (!string.IsNullOrWhiteSpace(model.Username))
        {
            var cleanUsername = model.Username.Trim();
            var existingUsername = await _unitOfWork.Repository<User>().FindAsync(u => u.Username == cleanUsername);
            if (existingUsername.Any())
            {
                throw new BusinessException(ErrorCodes.DuplicateUsername, "Tên đăng nhập này đã có người sử dụng. Vui lòng chọn tên khác!", 409);
            }
        }

        var user = new User
        {
            FullName = model.FullName.Trim(),
            Email = cleanEmail,
            Username = !string.IsNullOrWhiteSpace(model.Username) ? model.Username.Trim() : null,
            PhoneNumber = cleanPhone,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        // Mã hóa mật khẩu an toàn theo PBKDF2
        user.PasswordHash = _passwordHasher.HashPassword(user, model.Password);

        await _unitOfWork.Repository<User>().AddAsync(user);
        await _unitOfWork.SaveChangesAsync();

        // 5. Gán Role mặc định (Customer)
        var roles = await _unitOfWork.Repository<Role>().FindAsync(_ => true);
        var customerRole = roles.FirstOrDefault(r => r.RoleName == "Customer");

        var userRolesList = new List<string>();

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

        // 6. Nếu người dùng đăng ký dạng Seller -> Tạo hồ sơ Seller chờ duyệt (Pending)
        if (string.Equals(model.AccountType, "seller", StringComparison.OrdinalIgnoreCase))
        {
            var seller = new Seller
            {
                UserId = user.UserId,
                BusinessName = !string.IsNullOrWhiteSpace(model.ShopName) ? model.ShopName : model.FullName,
                Status = SellerStatus.Pending,
                CommissionRate = 5.00m,
                CreatedAt = DateTime.UtcNow
            };
            await _unitOfWork.Repository<Seller>().AddAsync(seller);
            userRolesList.Add("SellerPending");
        }

        await _unitOfWork.SaveChangesAsync();

        var primaryRole = userRolesList.FirstOrDefault() ?? "Customer";

        // 7. Tạo JWT & Refresh Token với mã băm SHA-256 lưu DB
        var accessToken = GenerateJwtToken(user, userRolesList);
        var (refreshToken, rawRefreshToken) = GenerateRefreshToken(ipAddress, user.UserId);

        await _unitOfWork.Repository<RefreshToken>().AddAsync(refreshToken);
        await _unitOfWork.SaveChangesAsync();

        return BuildAuthResponse(user, primaryRole, userRolesList, accessToken, rawRefreshToken);
    }

    /// <summary>
    /// Xác thực thông tin đăng nhập của người dùng qua Email hoặc Tên đăng nhập và mật khẩu.
    /// </summary>
    /// <param name="model">Thông tin đăng nhập tài khoản và mật khẩu.</param>
    /// <param name="ipAddress">Địa chỉ IP client thực hiện đăng nhập.</param>
    /// <returns>Dữ liệu phản hồi xác thực chứa Access Token và Refresh Token mới.</returns>
    /// <exception cref="BusinessException">Quăng ra khi thông tin đăng nhập không hợp lệ (HTTP 401) hoặc tài khoản bị khóa (HTTP 403).</exception>
    public async Task<AuthResponseDto> LoginAsync(LoginRequestDto model, string ipAddress)
    {
        // Cho phép đăng nhập bằng cả Email hoặc Tên đăng nhập (Username)
        var users = await _unitOfWork.Repository<User>().FindAsync(u =>
            u.Email == model.Email || (u.Username != null && u.Username == model.Email));
        var user = users.FirstOrDefault();

        if (user == null)
        {
            throw new BusinessException(ErrorCodes.InvalidCredentials, "Email hoặc mật khẩu không chính xác.", 401);
        }

        if (!user.IsActive)
        {
            throw new BusinessException(ErrorCodes.AccountLocked, "Tài khoản của bạn đã bị khóa. Vui lòng liên hệ quản trị viên.", 403);
        }

        var result = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, model.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            throw new BusinessException(ErrorCodes.InvalidCredentials, "Email hoặc mật khẩu không chính xác.", 401);
        }

        var roleNames = await GetUserRolesAsync(user.UserId);
        var primaryRole = DeterminePrimaryRole(roleNames);
        var sellerId = await GetApprovedSellerIdAsync(user.UserId);

        var accessToken = GenerateJwtToken(user, roleNames, sellerId);
        var (refreshToken, rawRefreshToken) = GenerateRefreshToken(ipAddress, user.UserId);

        await _unitOfWork.Repository<RefreshToken>().AddAsync(refreshToken);
        await _unitOfWork.SaveChangesAsync();

        return BuildAuthResponse(user, primaryRole, roleNames, accessToken, rawRefreshToken);
    }

    /// <summary>
    /// Làm mới phiên đăng nhập bằng Refresh Token, xác minh tính hợp lệ qua mã băm SHA-256 và luân chuyển token mới an toàn.
    /// </summary>
    /// <param name="model">Dữ liệu chứa chuỗi refresh token hiện tại.</param>
    /// <param name="ipAddress">Địa chỉ IP client yêu cầu làm mới token.</param>
    /// <param name="cancellationToken">Token hủy thao tác bất đồng bộ.</param>
    /// <returns>Dữ liệu phản hồi xác thực chứa cặp Access Token và Refresh Token mới.</returns>
    /// <exception cref="ValidationException">Quăng ra khi refresh token không đúng quy cách (HTTP 400).</exception>
    /// <exception cref="BusinessException">Quăng ra khi token hết hạn, bị thu hồi (HTTP 401) hoặc tài khoản bị khóa (HTTP 403).</exception>
    public async Task<AuthResponseDto> RefreshTokenAsync(
        RefreshTokenRequestDto model,
        string ipAddress,
        CancellationToken cancellationToken = default)
    {
        await _refreshTokenValidator.ValidateAndThrowAsync(model, cancellationToken);

        var incomingToken = model.RefreshToken.Trim();
        var hashedIncomingToken = HashToken(incomingToken);

        var matchingTokens = await _unitOfWork.Repository<RefreshToken>()
            .FindAsync(rt => rt.TokenHash == hashedIncomingToken);
        var existingToken = matchingTokens.FirstOrDefault();

        var utcNow = DateTime.UtcNow;
        if (existingToken == null || existingToken.RevokedAt != null || existingToken.ExpiresAt <= utcNow)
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
        var sellerId = await GetApprovedSellerIdAsync(user.UserId);

        var accessToken = GenerateJwtToken(user, roleNames, sellerId);
        var (newRefreshToken, newRawRefreshToken) = GenerateRefreshToken(ipAddress, user.UserId);

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            existingToken.RevokedAt = utcNow;
            existingToken.ReplacedByHash = newRefreshToken.TokenHash;

            _unitOfWork.Repository<RefreshToken>().Update(existingToken);
            await _unitOfWork.Repository<RefreshToken>().AddAsync(newRefreshToken);
            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return BuildAuthResponse(user, primaryRole, roleNames, accessToken, newRawRefreshToken);
    }

    /// <summary>
    /// Đăng xuất tài khoản người dùng bằng cách thu hồi Refresh Token hiện tại.
    /// </summary>
    /// <param name="model">Dữ liệu yêu cầu đăng xuất chứa Refresh Token.</param>
    /// <param name="cancellationToken">Token hủy bất đồng bộ.</param>
    public async Task LogoutAsync(LogoutRequestDto model, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(model?.RefreshToken))
        {
            return;
        }

        var incomingToken = model.RefreshToken.Trim();
        var hashedToken = HashToken(incomingToken);
        var matchingTokens = await _unitOfWork.Repository<RefreshToken>()
            .FindAsync(rt => rt.TokenHash == hashedToken || rt.TokenHash == incomingToken);
        var existingToken = matchingTokens.FirstOrDefault();

        if (existingToken != null && existingToken.RevokedAt == null)
        {
            existingToken.RevokedAt = DateTime.UtcNow;
            _unitOfWork.Repository<RefreshToken>().Update(existingToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Tra cứu danh sách tên vai trò của người dùng từ cơ sở dữ liệu.
    /// </summary>
    /// <param name="userId">Khóa chính của người dùng.</param>
    /// <returns>Danh sách tên các vai trò hợp lệ của người dùng.</returns>
    private async Task<List<string>> GetUserRolesAsync(long userId)
    {
        var userRoles = await _unitOfWork.Repository<UserRole>().FindAsync(ur => ur.UserId == userId);
        var allRoles = await _unitOfWork.Repository<Role>().FindAsync(_ => true);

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

    /// <summary>
    /// Tra cứu mã định danh người bán nếu người dùng đã có hồ sơ Seller ở trạng thái Approved.
    /// </summary>
    /// <param name="userId">Mã định danh người dùng.</param>
    /// <returns>Mã SellerId nếu hợp lệ, ngược lại null.</returns>
    private async Task<long?> GetApprovedSellerIdAsync(long userId)
    {
        var sellers = await _unitOfWork.Repository<Seller>()
            .FindAsync(s => s.UserId == userId && s.Status == SellerStatus.Approved);
        return sellers.FirstOrDefault()?.SellerId;
    }

    /// <summary>
    /// Xác định vai trò chính của người dùng dựa trên mức độ ưu tiên nghiệp vụ.
    /// </summary>
    /// <param name="roleNames">Tập danh sách các vai trò của người dùng.</param>
    /// <returns>Tên vai trò chính đại diện.</returns>
    private static string DeterminePrimaryRole(IReadOnlyCollection<string> roleNames)
    {
        if (roleNames.Contains("Admin")) return "Admin";
        if (roleNames.Contains("WarehouseManager")) return "WarehouseManager";
        if (roleNames.Contains("WarehouseStaff")) return "WarehouseStaff";
        if (roleNames.Contains("Seller")) return "Seller";
        return roleNames.FirstOrDefault() ?? "Customer";
    }

    /// <summary>
    /// Đóng gói đối tượng phản hồi xác thực trả về cho client.
    /// </summary>
    /// <param name="user">Thực thể người dùng.</param>
    /// <param name="primaryRole">Vai trò chính.</param>
    /// <param name="roleNames">Danh sách toàn bộ vai trò.</param>
    /// <param name="accessToken">Chuỗi JWT Access Token đã ký.</param>
    /// <param name="refreshToken">Chuỗi Refresh Token thô gửi cho client.</param>
    /// <returns>Đối tượng AuthResponseDto chuẩn hóa.</returns>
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

    /// <summary>
    /// Sinh chuỗi JWT Access Token kèm các Claims định danh, vai trò và thông tin người bán (nếu có).
    /// </summary>
    /// <param name="user">Thực thể người dùng.</param>
    /// <param name="roles">Danh sách vai trò của người dùng.</param>
    /// <param name="sellerId">Mã người bán đã duyệt nếu có.</param>
    /// <returns>Chuỗi JWT Token mã hóa bảo mật theo chuẩn HMAC-SHA256.</returns>
    private string GenerateJwtToken(User user, IEnumerable<string> roles, long? sellerId = null)
    {
        var jwtSettings = _configuration.GetSection("JwtSettings");
        var secretKey = jwtSettings["Secret"] ?? throw new InvalidOperationException("JWT Secret not configured");
        var key = Encoding.ASCII.GetBytes(secretKey);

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

        if (sellerId.HasValue)
        {
            claims.Add(new Claim("seller_id", sellerId.Value.ToString()));
        }

        foreach (var role in roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddMinutes(double.Parse(jwtSettings["AccessTokenExpirationMinutes"] ?? "60")),
            Issuer = jwtSettings["Issuer"],
            Audience = jwtSettings["Audience"],
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        var token = tokenHandler.CreateToken(tokenDescriptor);
        return tokenHandler.WriteToken(token);
    }

    /// <summary>
    /// Sinh chuỗi refresh token ngẫu nhiên an toàn 32 bytes qua CSPRNG và thực thể RefreshToken lưu trữ TokenHash (SHA-256).
    /// </summary>
    /// <param name="ipAddress">Địa chỉ IP client tạo yêu cầu.</param>
    /// <param name="userId">Mã định danh người dùng.</param>
    /// <returns>Bộ dữ liệu gồm thực thể RefreshToken lưu DB và chuỗi refresh token thô trả cho client.</returns>
    private static (RefreshToken Entity, string RawToken) GenerateRefreshToken(string ipAddress, long userId)
    {
        var randomNumber = new byte[32];
        RandomNumberGenerator.Fill(randomNumber);
        var rawToken = Convert.ToBase64String(randomNumber);
        var tokenHash = HashToken(rawToken);

        var entity = new RefreshToken
        {
            UserId = userId,
            TokenHash = tokenHash,
            ExpiresAt = DateTime.UtcNow.AddDays(7),
            CreatedAt = DateTime.UtcNow,
            CreatedByIp = ipAddress
        };

        return (entity, rawToken);
    }
}
