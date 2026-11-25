using ECommerceWarehouse.Domain.Entities.Catalog;
using ECommerceWarehouse.Domain.Entities.Identity;
using ECommerceWarehouse.Domain.Entities.Review;
using ECommerceWarehouse.Domain.Entities.Seller;
using ECommerceWarehouse.Domain.Entities.Warehouse;
using ECommerceWarehouse.Domain.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ECommerceWarehouse.Infrastructure.Data.Seed;

public static class DataSeeder
{
    public static async Task SeedAsync(IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var configuration = scope.ServiceProvider.GetService<IConfiguration>();
        var logger = scope.ServiceProvider.GetService<ILoggerFactory>()?.CreateLogger("DataSeeder");

        try
        {
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            if (!await context.Database.CanConnectAsync())
            {
                logger?.LogWarning("[DataSeeder] Không thể kết nối đến MySQL. Bỏ qua bước seed dữ liệu mẫu.");
                return;
            }

            // 0. Khắc phục lỗi hiển thị tiếng Việt (Mojibake) cho các bảng danh mục, vai trò, hãng vận chuyển
            await HealMojibakeDataAsync(context, logger);

            // 1. Seed Roles nếu chưa có
            if (!await context.Roles.AnyAsync())
            {
                var roles = new List<Role>
                {
                    new() { RoleName = "Admin", Description = "Quản trị viên hệ thống" },
                    new() { RoleName = "WarehouseManager", Description = "Quản lý kho hàng" },
                    new() { RoleName = "WarehouseStaff", Description = "Nhân viên vận hành kho" },
                    new() { RoleName = "Seller", Description = "Đối tác người bán hàng" },
                    new() { RoleName = "Customer", Description = "Khách hàng mua sắm" },
                    new() { RoleName = "CustomerSupport", Description = "Hỗ trợ khách hàng" },
                };

                await context.Roles.AddRangeAsync(roles);
                await context.SaveChangesAsync();
            }

            // 1b. Seed Danh mục gốc nếu chưa có
            if (!await context.Categories.AnyAsync())
            {
                var defaultCategories = new List<Category>
                {
                    new() { CategoryName = "Điện thoại & Phụ kiện", Description = "Điện thoại, ốp lưng, sạc, tai nghe", IsActive = true },
                    new() { CategoryName = "Máy tính & Laptop", Description = "Laptop, linh kiện, phụ kiện máy tính", IsActive = true },
                    new() { CategoryName = "Thời trang", Description = "Quần áo, giày dép, phụ kiện", IsActive = true },
                    new() { CategoryName = "Nhà cửa & Đời sống", Description = "Đồ gia dụng, nội thất, dụng cụ", IsActive = true },
                    new() { CategoryName = "Sức khỏe & Làm đẹp", Description = "Mỹ phẩm, chăm sóc cá nhân", IsActive = true },
                    new() { CategoryName = "Thực phẩm & Đồ uống", Description = "Thực phẩm khô, đồ uống, đồ ăn vặt", IsActive = true },
                };

                await context.Categories.AddRangeAsync(defaultCategories);
                await context.SaveChangesAsync();
            }

            // 2. Lấy mật khẩu seed mẫu từ cấu hình dev (không ghi cứng mật khẩu thật trong code)
            var seedPassword = configuration?["SeedSettings:DefaultPassword"];
            if (string.IsNullOrWhiteSpace(seedPassword))
            {
                var env = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
                if (!string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase))
                {
                    logger?.LogInformation("[DataSeeder] Bỏ qua seed tài khoản mẫu ngoài môi trường Development.");
                    return;
                }

                // Hằng fallback chỉ dùng cho môi trường dev cục bộ khi chưa cấu hình SeedSettings
                seedPassword = "DevSeed@123";
            }

            var allRoles = await context.Roles.ToDictionaryAsync(r => r.RoleName, r => r.RoleId);
            var passwordHasher = new PasswordHasher<User>();

            // 3. Seed 5 tài khoản mẫu cho 4 vai trò (bao gồm manager1 & manager2 cho nghiệp vụ tách quyền kho)
            var demoUsers = new List<(string Email, string Username, string FullName, string RoleName)>
            {
                ("admin@gmail.com", "admin", "Quản trị viên Hệ thống", "Admin"),
                ("manager1@gmail.com", "manager1", "Nguyễn Văn Kho 1 (Thủ kho 1)", "WarehouseManager"),
                ("manager2@gmail.com", "manager2", "Trần Văn Kho 2 (Thủ kho 2)", "WarehouseManager"),
                ("seller@gmail.com", "seller", "Trần Thị Shop (Người bán)", "Seller"),
                ("customer@gmail.com", "customer", "Lê Hoàng Khách (Khách hàng)", "Customer"),
            };

            var createdCount = 0;
            foreach (var (email, username, fullName, roleName) in demoUsers)
            {
                if (!await context.Users.AnyAsync(u => u.Email == email || u.Username == username))
                {
                    var user = new User
                    {
                        FullName = fullName,
                        Email = email,
                        Username = username,
                        PhoneNumber = "0988123456",
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    };
                    user.PasswordHash = passwordHasher.HashPassword(user, seedPassword);

                    await context.Users.AddAsync(user);
                    await context.SaveChangesAsync();

                    if (allRoles.TryGetValue(roleName, out var roleId))
                    {
                        await context.UserRoles.AddAsync(new UserRole
                        {
                            UserId = user.UserId,
                            RoleId = roleId,
                            AssignedAt = DateTime.UtcNow
                        });
                    }

                    // Nếu là Seller thì tạo thêm bản ghi Seller & Shop mẫu
                    if (roleName == "Seller")
                    {
                        var seller = new Seller
                        {
                            UserId = user.UserId,
                            BusinessName = "Công ty TNHH Thiết Bị Số Modu+",
                            TaxCode = "0109988776",
                            Description = "Chuyên phân phối thiết bị công nghệ & gia dụng cao cấp.",
                            Status = SellerStatus.Approved,
                            ApprovedAt = DateTime.UtcNow,
                            CommissionRate = 5.00m,
                            CreatedAt = DateTime.UtcNow
                        };
                        await context.Sellers.AddAsync(seller);
                        await context.SaveChangesAsync();

                        var shop = new Shop
                        {
                            SellerId = seller.SellerId,
                            ShopName = "Modu Official Flagship Store",
                            Description = "Gian hàng chính hãng thiết bị công nghệ và đời sống",
                            IsActive = true,
                            CreatedAt = DateTime.UtcNow
                        };
                        await context.Shops.AddAsync(shop);
                    }

                    await context.SaveChangesAsync();
                    createdCount++;
                }
            }

            if (createdCount > 0)
            {
                logger?.LogInformation("[DataSeeder] Đã nạp {Count} tài khoản mẫu mới vào CSDL.", createdCount);
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "[DataSeeder] Lỗi xảy ra trong quá trình seed dữ liệu ban đầu.");
        }
    }

    /// <summary>
    /// Tự động kiểm tra và sửa lỗi mã hóa ký tự tiếng Việt (Mojibake) cho danh mục, vai trò,
    /// hãng vận chuyển và kho sàn khi dữ liệu được nạp qua CLI với charset không phải utf8mb4.
    /// </summary>
    /// <param name="context">DbContext kết nối tới cơ sở dữ liệu.</param>
    /// <param name="logger">Logger phục vụ ghi nhận kết quả khắc phục lỗi bảng mã.</param>
    private static async Task HealMojibakeDataAsync(ApplicationDbContext context, ILogger? logger)
    {
        // 1. Chữa lành và đảm bảo danh mục gốc có đầy đủ tiếng Việt chuẩn
        var rootCategories = await context.Categories.Where(c => c.ParentCategoryId == null).ToListAsync();
        if (rootCategories.Count == 0)
        {
            var defaultCategories = new List<Category>
            {
                new() { CategoryName = "Điện thoại & Phụ kiện", Description = "Điện thoại, ốp lưng, sạc, tai nghe", IsActive = true },
                new() { CategoryName = "Máy tính & Laptop", Description = "Laptop, linh kiện, phụ kiện máy tính", IsActive = true },
                new() { CategoryName = "Thời trang", Description = "Quần áo, giày dép, phụ kiện", IsActive = true },
                new() { CategoryName = "Nhà cửa & Đời sống", Description = "Đồ gia dụng, nội thất, dụng cụ", IsActive = true },
                new() { CategoryName = "Sức khỏe & Làm đẹp", Description = "Mỹ phẩm, chăm sóc cá nhân", IsActive = true },
                new() { CategoryName = "Thực phẩm & Đồ uống", Description = "Thực phẩm khô, đồ uống, đồ ăn vặt", IsActive = true }
            };
            await context.Categories.AddRangeAsync(defaultCategories);
            logger?.LogInformation("[DataSeeder] Đã khởi tạo 6 danh mục gốc tiếng Việt chuẩn.");
        }
        else
        {
            var healedCount = 0;
            foreach (var cat in rootCategories)
            {
                var originalName = cat.CategoryName;
                var (cleanName, cleanDesc) = ResolveCategoryMetadata(originalName);
                if (cleanName != originalName || cat.Description != cleanDesc)
                {
                    cat.CategoryName = cleanName;
                    cat.Description = cleanDesc;
                    healedCount++;
                }
            }
            if (healedCount > 0)
            {
                logger?.LogInformation("[DataSeeder] Đã khắc phục lỗi hiển thị cho {Count} danh mục.", healedCount);
            }
        }

        // 2. Chữa lành mô tả tiếng Việt của Roles
        var roles = await context.Roles.ToListAsync();
        var roleDescriptions = new Dictionary<string, string>
        {
            ["Admin"] = "Quản trị hệ thống: người dùng, phân quyền, duyệt seller/sản phẩm, xem nhật ký",
            ["Customer"] = "Khách hàng: mua hàng, theo dõi đơn, yêu cầu trả hàng, đánh giá",
            ["Seller"] = "Người bán: quản lý shop, sản phẩm, xử lý đơn của mình, gửi hàng vào kho sàn",
            ["WarehouseManager"] = "Quản lý kho: duyệt phiếu nhập/xuất/điều chuyển/kiểm kê, xem báo cáo kho",
            ["WarehouseStaff"] = "Nhân viên kho: nhận hàng, cất kệ, soạn hàng, đóng gói, kiểm tra hàng hoàn",
            ["CustomerSupport"] = "Chăm sóc khách hàng: tra cứu đơn, hỗ trợ hủy/đổi/trả"
        };
        foreach (var role in roles)
        {
            if (roleDescriptions.TryGetValue(role.RoleName, out var correctDesc) && role.Description != correctDesc)
            {
                role.Description = correctDesc;
            }
        }

        // 3. Chữa lành tên hãng vận chuyển
        var carriers = await context.Carriers.ToListAsync();
        var carrierNames = new Dictionary<string, string>
        {
            ["GHN"] = "Giao Hàng Nhanh",
            ["GHTK"] = "Giao Hàng Tiết Kiệm",
            ["VTP"] = "Viettel Post",
            ["JT"] = "J&T Express",
            ["SPX"] = "SPX Express"
        };
        foreach (var carrier in carriers)
        {
            if (carrierNames.TryGetValue(carrier.CarrierCode, out var correctName) && carrier.CarrierName != correctName)
            {
                carrier.CarrierName = correctName;
            }
        }

        // 4. Chữa lành tên kho sàn mặc định
        var platformWh = await context.Warehouses.FirstOrDefaultAsync(w => w.WarehouseType == "Platform");
        if (platformWh != null && (platformWh.WarehouseName != "Kho sàn Hà Nội" || platformWh.Address != "Hà Nội (cập nhật địa chỉ thực tế)"))
        {
            platformWh.WarehouseName = "Kho sàn Hà Nội";
            platformWh.Address = "Hà Nội (cập nhật địa chỉ thực tế)";
        }

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Phục hồi tên và mô tả danh mục chuẩn từ tên bị lỗi mã hóa ký tự.
    /// </summary>
    /// <param name="input">Tên danh mục nhận từ CSDL có thể chứa ký tự mojibake.</param>
    /// <returns>Bộ đôi gồm Tên chuẩn và Mô tả chuẩn.</returns>
    private static (string Name, string Description) ResolveCategoryMetadata(string input)
    {
        var lower = input.ToLower();
        if (lower.Contains("tho") || lower.Contains("ki") || input.StartsWith("Äi"))
        {
            return ("Điện thoại & Phụ kiện", "Điện thoại, ốp lưng, sạc, tai nghe");
        }
        if (lower.Contains("laptop") || lower.Contains("tã") || lower.Contains("mãy"))
        {
            return ("Máy tính & Laptop", "Laptop, linh kiện, phụ kiện máy tính");
        }
        if (lower.Contains("trang") || input.StartsWith("Thá»i"))
        {
            return ("Thời trang", "Quần áo, giày dép, phụ kiện");
        }
        if (lower.Contains("cá»") || lower.Contains("sá»") || input.StartsWith("NhÃ"))
        {
            return ("Nhà cửa & Đời sống", "Đồ gia dụng, nội thất, dụng cụ");
        }
        if (lower.Contains("khá»") || lower.Contains("đáº") || input.StartsWith("Sá»"))
        {
            return ("Sức khỏe & Làm đẹp", "Mỹ phẩm, chăm sóc cá nhân");
        }
        if (lower.Contains("pháº") || lower.Contains("uá»") || input.StartsWith("Thá»±c"))
        {
            return ("Thực phẩm & Đồ uống", "Thực phẩm khô, đồ uống, đồ ăn vặt");
        }
        return (input, "");
    }
}
