// Thao tác với chuỗi token định danh JWT và đọc các giá trị Claim bảo mật.
using System.IdentityModel.Tokens.Jwt;
// Xây dựng cây biểu thức Lambda cho việc tra cứu trên bộ nhớ giả lập.
using System.Linq.Expressions;
// Định nghĩa các hằng số Claim chuẩn danh tính và vai trò người dùng.
using System.Security.Claims;
// Hợp đồng Unit of Work và Generic Repository trừu tượng hóa tầng dữ liệu.
using ECommerceWarehouse.Application.Contracts.Persistence;
// Các đối tượng DTO truyền nhận dữ liệu đăng ký, đăng nhập và làm mới phiên xác thực.
using ECommerceWarehouse.Application.DTOs.Identity;
// Dịch vụ nghiệp vụ xác thực người dùng và quản lý chu kỳ sống của Refresh Token.
using ECommerceWarehouse.Application.Services;
// Bộ quy chuẩn kiểm tra tính hợp lệ của DTO làm mới token từ FluentValidation.
using ECommerceWarehouse.Application.Validators.Identity;
// Các hằng số định nghĩa tên vai trò người dùng trong hệ thống (Customer, Seller, Admin).
using ECommerceWarehouse.Domain.Constants;
// Các thực thể miền định danh User, Role, UserRole và RefreshToken.
using ECommerceWarehouse.Domain.Entities.Identity;
// Các lớp ngoại lệ nghiệp vụ và mã lỗi chuẩn hóa toàn hệ thống.
using ECommerceWarehouse.Domain.Exceptions;
// Giao diện xử lý ngoại lệ kiểm tra tính hợp lệ từ FluentValidation.
using FluentValidation;
// Bộ băm và xác thực mật khẩu người dùng chuẩn PBKDF2 của ASP.NET Core Identity.
using Microsoft.AspNetCore.Identity;
// Cung cấp cấu hình giả lập bộ nhớ cho các tham số JWT Secret và Expiration.
using Microsoft.Extensions.Configuration;
// Thư viện kiểm thử xUnit cho các phương thức kiểm tra đơn vị.
using Xunit;

namespace ECommerceWarehouse.UnitTests.Services;

/// <summary>
/// Bộ kiểm thử đơn vị cho AuthService, tập trung xác thực cơ chế làm mới token qua mã băm SHA-256,
/// luân chuyển token, và kiểm tra quăng các ngoại lệ có định kiểu (ValidationException, BusinessException).
/// </summary>
public class AuthServiceRefreshTests
{
    /// <summary>
    /// Kho lưu trữ dữ liệu giả lập trong bộ nhớ phục vụ kiểm thử đơn vị độc lập với cơ sở dữ liệu thật.
    /// </summary>
    /// <typeparam name="T">Kiểu thực thể miền được quản lý.</typeparam>
    private sealed class InMemoryRepo<T> : IGenericRepository<T> where T : class
    {
        private readonly Func<T, long>? _idSelector;

        /// <summary>
        /// Danh sách các phần tử thực thể đang lưu trữ trong bộ nhớ.
        /// </summary>
        public List<T> Items { get; } = [];

        /// <summary>
        /// Khởi tạo kho lưu trữ với hàm chọn khóa chính nếu có.
        /// </summary>
        /// <param name="idSelector">Hàm trích xuất khóa chính từ thực thể.</param>
        public InMemoryRepo(Func<T, long>? idSelector = null) => _idSelector = idSelector;

        /// <summary>
        /// Tra cứu thực thể theo khóa chính dạng số nguyên 64-bit.
        /// </summary>
        /// <param name="id">Mã định danh duy nhất của thực thể.</param>
        /// <returns>Thực thể nếu tìm thấy, ngược lại trả về null.</returns>
        public Task<T?> GetByIdAsync(long id)
            => Task.FromResult(_idSelector == null ? null : Items.FirstOrDefault(x => _idSelector(x) == id));

        /// <summary>
        /// Lọc danh sách thực thể thỏa mãn biểu thức điều kiện logic.
        /// </summary>
        /// <param name="predicate">Biểu thức lọc điều kiện.</param>
        /// <returns>Tập hợp các thực thể thỏa mãn điều kiện lọc.</returns>
        public Task<IEnumerable<T>> FindAsync(Expression<Func<T, bool>> predicate)
            => Task.FromResult<IEnumerable<T>>(Items.Where(predicate.Compile()).ToList());

        /// <summary>
        /// Thêm mới một thực thể vào kho lưu trữ trong bộ nhớ.
        /// </summary>
        /// <param name="entity">Thực thể cần thêm mới.</param>
        public Task AddAsync(T entity)
        {
            Items.Add(entity);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Đánh dấu cập nhật thực thể trong bộ nhớ.
        /// </summary>
        /// <param name="entity">Thực thể cần cập nhật.</param>
        public void Update(T entity) { }

        /// <summary>
        /// Xóa bỏ thực thể khỏi danh sách trong bộ nhớ.
        /// </summary>
        /// <param name="entity">Thực thể cần xóa bỏ.</param>
        public void Remove(T entity) => Items.Remove(entity);
    }

    /// <summary>
    /// Đơn vị công việc giả lập điều phối các kho lưu trữ dữ liệu bộ nhớ.
    /// </summary>
    private sealed class TestUnitOfWork : IUnitOfWork
    {
        private readonly Dictionary<Type, object> _repos = new();

        /// <summary>
        /// Đăng ký kho lưu trữ cụ thể cho một kiểu thực thể nhất định.
        /// </summary>
        /// <typeparam name="T">Kiểu thực thể miền.</typeparam>
        /// <param name="repo">Kho lưu trữ tương ứng trong bộ nhớ.</param>
        public void Register<T>(InMemoryRepo<T> repo) where T : class => _repos[typeof(T)] = repo;

        /// <summary>
        /// Lấy hoặc tạo mới kho lưu trữ tương ứng với kiểu thực thể T.
        /// </summary>
        /// <typeparam name="T">Kiểu thực thể miền.</typeparam>
        /// <returns>Kho lưu trữ thực thi giao diện IGenericRepository.</returns>
        public IGenericRepository<T> Repository<T>() where T : class
        {
            if (_repos.TryGetValue(typeof(T), out var repo)) return (IGenericRepository<T>)repo;
            var created = new InMemoryRepo<T>();
            _repos[typeof(T)] = created;
            return created;
        }

        /// <summary>
        /// Giả lập lưu trữ các thay đổi giao dịch vào cơ sở dữ liệu.
        /// </summary>
        /// <param name="cancellationToken">Token hủy thao tác bất đồng bộ.</param>
        /// <returns>Số bản ghi bị ảnh hưởng.</returns>
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);

        /// <summary>
        /// Giả lập thực thi khối logic bên trong một giao dịch an toàn.
        /// </summary>
        /// <param name="operation">Khối lệnh thực thi.</param>
        /// <param name="cancellationToken">Token hủy thao tác bất đồng bộ.</param>
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
            => operation(cancellationToken);

        /// <summary>
        /// Giải phóng các tài nguyên giao dịch giả lập.
        /// </summary>
        public void Dispose() { }
    }

    /// <summary>
    /// Thiết lập hệ thống kiểm thử (SUT) bao gồm AuthService cùng các kho lưu trữ giả lập và tài khoản thử nghiệm.
    /// </summary>
    /// <returns>Bộ đối tượng gồm dịch vụ xác thực và các kho lưu trữ người dùng, vai trò, refresh token.</returns>
    private static (
        AuthService Service,
        InMemoryRepo<User> Users,
        InMemoryRepo<UserRole> UserRoles,
        InMemoryRepo<RefreshToken> RefreshTokens) CreateSut()
    {
        var users = new InMemoryRepo<User>(u => u.UserId);
        var roles = new InMemoryRepo<Role>(r => r.RoleId);
        var userRoles = new InMemoryRepo<UserRole>();
        var refreshTokens = new InMemoryRepo<RefreshToken>(rt => rt.RefreshTokenId);

        roles.Items.AddRange([
            new Role { RoleId = 1, RoleName = RoleNames.Customer },
            new Role { RoleId = 2, RoleName = RoleNames.Seller }
        ]);

        var user = new User
        {
            UserId = 10,
            Username = "khach10",
            FullName = "Nguyễn Văn A",
            Email = "khach10@gmail.com",
            IsActive = true
        };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, "Password123!");
        users.Items.Add(user);

        userRoles.Items.Add(new UserRole { UserId = 10, RoleId = 1 });
        userRoles.Items.Add(new UserRole { UserId = 10, RoleId = 2 }); // Seller role vừa được Admin cấp

        refreshTokens.Items.Add(new RefreshToken
        {
            RefreshTokenId = 1,
            UserId = 10,
            TokenHash = AuthService.HashToken("valid-refresh-token-value"),
            ExpiresAt = DateTime.UtcNow.AddDays(3),
            CreatedAt = DateTime.UtcNow.AddMinutes(-5)
        });

        var uow = new TestUnitOfWork();
        uow.Register(users);
        uow.Register(roles);
        uow.Register(userRoles);
        uow.Register(refreshTokens);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:Secret"] = "SuperSecretTestSigningKeyForUnitTests1234567890!",
                ["JwtSettings:Issuer"] = "TestIssuer",
                ["JwtSettings:Audience"] = "TestAudience",
                ["JwtSettings:AccessTokenExpirationMinutes"] = "60"
            })
            .Build();

        var service = new AuthService(uow, config, new RefreshTokenRequestValidator());
        return (service, users, userRoles, refreshTokens);
    }

    /// <summary>
    /// Xác nhận RefreshTokenAsync tra cứu token qua mã băm SHA-256 thành công, thu hồi token cũ, băm token mới và cập nhật vai trò mới vào JWT.
    /// </summary>
    [Fact]
    public async Task RefreshTokenAsync_ValidToken_RotatesTokenAndReloadsLatestRolesIntoJwt()
    {
        var (service, _, _, refreshTokens) = CreateSut();

        var response = await service.RefreshTokenAsync(
            new RefreshTokenRequestDto { RefreshToken = "valid-refresh-token-value" },
            "127.0.0.1");

        Assert.Contains(RoleNames.Customer, response.Roles);
        Assert.Contains(RoleNames.Seller, response.Roles);
        Assert.Equal(RoleNames.Seller, response.Role);
        Assert.NotEqual("valid-refresh-token-value", response.RefreshToken);

        var oldToken = refreshTokens.Items.Single(rt => rt.RefreshTokenId == 1);
        Assert.NotNull(oldToken.RevokedAt);
        Assert.Equal(AuthService.HashToken(response.RefreshToken), oldToken.ReplacedByHash);
        Assert.Equal(2, refreshTokens.Items.Count);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(response.AccessToken);
        var roleClaims = jwt.Claims.Where(c => c.Type == ClaimTypes.Role || c.Type == "role").Select(c => c.Value).ToList();
        Assert.Contains(RoleNames.Seller, roleClaims);
    }

    /// <summary>
    /// Xác nhận khi refresh token đã bị thu hồi trước đó, dịch vụ quăng BusinessException với mã lỗi InvalidRefreshToken (HTTP 401).
    /// </summary>
    [Fact]
    public async Task RefreshTokenAsync_RevokedToken_Throws401InvalidRefreshToken()
    {
        var (service, _, _, refreshTokens) = CreateSut();
        refreshTokens.Items[0].RevokedAt = DateTime.UtcNow.AddMinutes(-1);

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RefreshTokenAsync(new RefreshTokenRequestDto { RefreshToken = "valid-refresh-token-value" }, "127.0.0.1"));

        Assert.Equal(401, ex.HttpStatus);
        Assert.Equal(ErrorCodes.InvalidRefreshToken, ex.Code);
    }

    /// <summary>
    /// Xác nhận khi gửi refresh token không tồn tại trong DB (sau khi băm SHA-256), dịch vụ quăng BusinessException với HTTP 401.
    /// </summary>
    [Fact]
    public async Task RefreshTokenAsync_NonExistentToken_Throws401InvalidRefreshToken()
    {
        var (service, _, _, _) = CreateSut();

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RefreshTokenAsync(new RefreshTokenRequestDto { RefreshToken = "unknown-non-existent-token-value" }, "127.0.0.1"));

        Assert.Equal(401, ex.HttpStatus);
        Assert.Equal(ErrorCodes.InvalidRefreshToken, ex.Code);
    }

    /// <summary>
    /// Xác nhận khi refresh token đã quá hạn sử dụng, dịch vụ quăng BusinessException với HTTP 401.
    /// </summary>
    [Fact]
    public async Task RefreshTokenAsync_ExpiredToken_Throws401InvalidRefreshToken()
    {
        var (service, _, _, refreshTokens) = CreateSut();
        refreshTokens.Items[0].ExpiresAt = DateTime.UtcNow.AddMinutes(-10);

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RefreshTokenAsync(new RefreshTokenRequestDto { RefreshToken = "valid-refresh-token-value" }, "127.0.0.1"));

        Assert.Equal(401, ex.HttpStatus);
        Assert.Equal(ErrorCodes.InvalidRefreshToken, ex.Code);
    }

    /// <summary>
    /// Xác nhận khi tài khoản người dùng bị vô hiệu hóa (IsActive = false), dịch vụ quăng BusinessException với AccountLocked (HTTP 403).
    /// </summary>
    [Fact]
    public async Task RefreshTokenAsync_LockedUser_Throws403AccountLocked()
    {
        var (service, users, _, _) = CreateSut();
        users.Items[0].IsActive = false;

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RefreshTokenAsync(new RefreshTokenRequestDto { RefreshToken = "valid-refresh-token-value" }, "127.0.0.1"));

        Assert.Equal(403, ex.HttpStatus);
        Assert.Equal(ErrorCodes.AccountLocked, ex.Code);
    }

    /// <summary>
    /// Xác nhận khi chuỗi refresh token rỗng hoặc chứa khoảng trắng, FluentValidation quăng ValidationException (HTTP 400).
    /// </summary>
    [Fact]
    public async Task RefreshTokenAsync_EmptyToken_ThrowsValidationException()
    {
        var (service, _, _, _) = CreateSut();

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.RefreshTokenAsync(new RefreshTokenRequestDto { RefreshToken = "   " }, "127.0.0.1"));
    }

    [Fact]
    public async Task LogoutAsync_ValidToken_SetsRevokedAt()
    {
        var (service, _, _, refreshTokens) = CreateSut();
        Assert.Null(refreshTokens.Items[0].RevokedAt);

        await service.LogoutAsync(new LogoutRequestDto { RefreshToken = "valid-refresh-token-value" });

        var token = refreshTokens.Items.Single(rt => rt.RefreshTokenId == 1);
        Assert.NotNull(token.RevokedAt);
    }

    [Fact]
    public async Task LogoutAsync_NonExistentOrEmptyToken_DoesNotThrow()
    {
        var (service, _, _, _) = CreateSut();

        await service.LogoutAsync(new LogoutRequestDto { RefreshToken = "non-existent-token" });
        await service.LogoutAsync(new LogoutRequestDto { RefreshToken = "" });
    }

    [Fact]
    public async Task RegisterAsync_ValidNonGmailDomain_Succeeds()
    {
        var (service, users, _, _) = CreateSut();

        var registerDto = new RegisterRequestDto
        {
            FullName = "Trần Doanh Nghiệp",
            Email = "seller@emarket.vn",
            PhoneNumber = "0912345678",
            Password = "Password@123",
            Username = "doanhnghiep01"
        };

        var response = await service.RegisterAsync(registerDto, "127.0.0.1");

        Assert.NotNull(response);
        Assert.Equal("seller@emarket.vn", response.Email);
        Assert.False(string.IsNullOrWhiteSpace(response.RefreshToken));
        Assert.Contains(users.Items, u => u.Email == "seller@emarket.vn");
    }

    /// <summary>
    /// Xác nhận LoginAsync lưu refresh token dưới dạng chuỗi băm SHA-256 vào DB và trả token thô cho client.
    /// </summary>
    [Fact]
    public async Task LoginAsync_ValidCredentials_PersistsHashedRefreshTokenAndReturnsRawToken()
    {
        var (service, _, _, refreshTokens) = CreateSut();

        var response = await service.LoginAsync(new LoginRequestDto
        {
            Email = "khach10@gmail.com",
            Password = "Password123!"
        }, "127.0.0.1");

        Assert.False(string.IsNullOrWhiteSpace(response.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(response.RefreshToken));

        var expectedHash = AuthService.HashToken(response.RefreshToken);
        var storedToken = refreshTokens.Items.FirstOrDefault(rt => rt.TokenHash == expectedHash);
        Assert.NotNull(storedToken);
        Assert.Equal(10, storedToken.UserId);
        Assert.NotEqual(response.RefreshToken, storedToken.TokenHash);
    }

    /// <summary>
    /// Xác nhận khi mật khẩu đăng nhập sai, dịch vụ quăng BusinessException với mã lỗi InvalidCredentials (HTTP 401).
    /// </summary>
    [Fact]
    public async Task LoginAsync_InvalidPassword_Throws401InvalidCredentials()
    {
        var (service, _, _, _) = CreateSut();

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.LoginAsync(new LoginRequestDto
            {
                Email = "khach10@gmail.com",
                Password = "WrongPassword123!"
            }, "127.0.0.1"));

        Assert.Equal(401, ex.HttpStatus);
        Assert.Equal(ErrorCodes.InvalidCredentials, ex.Code);
    }

    /// <summary>
    /// Xác nhận khi email đăng nhập không tồn tại trong hệ thống, dịch vụ quăng BusinessException với mã lỗi InvalidCredentials (HTTP 401).
    /// </summary>
    [Fact]
    public async Task LoginAsync_UnknownUser_Throws401InvalidCredentials()
    {
        var (service, _, _, _) = CreateSut();

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.LoginAsync(new LoginRequestDto
            {
                Email = "unknown@gmail.com",
                Password = "Password123!"
            }, "127.0.0.1"));

        Assert.Equal(401, ex.HttpStatus);
        Assert.Equal(ErrorCodes.InvalidCredentials, ex.Code);
    }

    /// <summary>
    /// Xác nhận khi tài khoản đăng nhập bị vô hiệu hóa (IsActive = false), dịch vụ quăng BusinessException với AccountLocked (HTTP 403).
    /// </summary>
    [Fact]
    public async Task LoginAsync_LockedUser_Throws403AccountLocked()
    {
        var (service, users, _, _) = CreateSut();
        users.Items[0].IsActive = false;

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.LoginAsync(new LoginRequestDto
            {
                Email = "khach10@gmail.com",
                Password = "Password123!"
            }, "127.0.0.1"));

        Assert.Equal(403, ex.HttpStatus);
        Assert.Equal(ErrorCodes.AccountLocked, ex.Code);
    }

    /// <summary>
    /// Xác nhận đăng ký với email đã tồn tại quăng BusinessException với mã lỗi DuplicateEmail (HTTP 409).
    /// </summary>
    [Fact]
    public async Task RegisterAsync_DuplicateEmail_Throws409BusinessException()
    {
        var (service, _, _, _) = CreateSut();

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RegisterAsync(new RegisterRequestDto
            {
                Email = "khach10@gmail.com",
                PhoneNumber = "0901234567",
                FullName = "Nguyễn Văn B",
                Password = "Password123!"
            }, "127.0.0.1"));

        Assert.Equal(409, ex.HttpStatus);
        Assert.Equal(ErrorCodes.DuplicateEmail, ex.Code);
    }

    /// <summary>
    /// Xác nhận đăng ký với tên đăng nhập (Username) đã tồn tại quăng BusinessException với mã lỗi DuplicateUsername (HTTP 409).
    /// </summary>
    [Fact]
    public async Task RegisterAsync_DuplicateUsername_Throws409BusinessException()
    {
        var (service, _, _, _) = CreateSut();

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RegisterAsync(new RegisterRequestDto
            {
                Email = "newuser@gmail.com",
                Username = "khach10",
                PhoneNumber = "0901234567",
                FullName = "Nguyễn Văn C",
                Password = "Password123!"
            }, "127.0.0.1"));

        Assert.Equal(409, ex.HttpStatus);
        Assert.Equal(ErrorCodes.DuplicateUsername, ex.Code);
    }

    /// <summary>
    /// Xác nhận đăng ký với email không đúng định dạng quăng BusinessException (HTTP 400).
    /// </summary>
    [Fact]
    public async Task RegisterAsync_InvalidEmailFormat_ThrowsBusinessException()
    {
        var (service, _, _, _) = CreateSut();

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RegisterAsync(new RegisterRequestDto
            {
                Email = "invalid-email-format",
                PhoneNumber = "0901234567",
                FullName = "Nguyễn Văn D",
                Password = "Password123!"
            }, "127.0.0.1"));

        Assert.Equal(400, ex.HttpStatus);
        Assert.Equal(ErrorCodes.ValidationError, ex.Code);
    }

    /// <summary>
    /// Xác nhận đăng ký với số điện thoại sai quy cách nhà mạng VN quăng BusinessException (HTTP 400).
    /// </summary>
    [Fact]
    public async Task RegisterAsync_InvalidPhoneFormat_ThrowsBusinessException()
    {
        var (service, _, _, _) = CreateSut();

        var ex = await Assert.ThrowsAsync<BusinessException>(() =>
            service.RegisterAsync(new RegisterRequestDto
            {
                Email = "validuser@gmail.com",
                PhoneNumber = "12345",
                FullName = "Nguyễn Văn E",
                Password = "Password123!"
            }, "127.0.0.1"));

        Assert.Equal(400, ex.HttpStatus);
        Assert.Equal(ErrorCodes.ValidationError, ex.Code);
    }
}
