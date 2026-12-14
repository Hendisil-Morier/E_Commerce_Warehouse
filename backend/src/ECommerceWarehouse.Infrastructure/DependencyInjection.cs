using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Services.AI;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using ECommerceWarehouse.Infrastructure.Services;
using ECommerceWarehouse.Infrastructure.Services.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ECommerceWarehouse.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        string? contentRootPath = null,
        bool isDevelopment = false)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseMySql(
                connectionString,
                ServerVersion.AutoDetect(connectionString),
                mySqlOptions => mySqlOptions.EnableRetryOnFailure(3)
            ));

        var fileStorageOptions = BuildFileStorageOptions(configuration, contentRootPath);
        services.AddSingleton(fileStorageOptions);
        services.AddScoped<IFileStorageService, LocalFileStorageService>();

        var cloudinaryOptions = BuildCloudinaryOptions(configuration);
        services.AddSingleton(cloudinaryOptions);

        var geminiOptions = BuildGeminiOptions(configuration);
        services.AddSingleton(geminiOptions);

        var recommendationOptions = BuildRecommendationOptions(configuration);
        services.AddSingleton(recommendationOptions);
        services.AddSingleton<IRecommendationCacheInvalidator, RecommendationCacheInvalidator>();

        var vnPayOptions = BuildVnPayOptions(configuration);
        services.AddSingleton(vnPayOptions);
        services.AddScoped<IVnPayService, VnPayService>();

        var sePayOptions = BuildSePayOptions(configuration);
        services.AddSingleton(sePayOptions);
        services.AddScoped<ISePayService, SePayService>();
        services.AddSingleton<AiQuotaGuard>();
        services.AddSingleton<IAppCache, MemoryAppCache>();

        var emailSection = configuration.GetSection(EmailSettings.SectionName);
        var emailSettings = new EmailSettings
        {
            Host = emailSection[nameof(EmailSettings.Host)]?.Trim() ?? string.Empty,
            Port = int.TryParse(emailSection[nameof(EmailSettings.Port)], out var port) && port > 0 ? port : 587,
            User = emailSection[nameof(EmailSettings.User)]?.Trim() ?? string.Empty,
            Password = emailSection[nameof(EmailSettings.Password)] ?? string.Empty,
            FromName = string.IsNullOrWhiteSpace(emailSection[nameof(EmailSettings.FromName)])
                ? "KHO SÀN+"
                : emailSection[nameof(EmailSettings.FromName)]!.Trim(),
            FromAddress = emailSection[nameof(EmailSettings.FromAddress)]?.Trim() ?? string.Empty,
            IsDevelopment = isDevelopment
        };
        if (!isDevelopment &&
            (string.IsNullOrWhiteSpace(emailSettings.Host) ||
             string.IsNullOrWhiteSpace(emailSettings.User) ||
             string.IsNullOrWhiteSpace(emailSettings.Password) ||
             string.IsNullOrWhiteSpace(emailSettings.FromAddress)))
        {
            throw new InvalidOperationException(
                "EmailSettings SMTP chưa được cấu hình đầy đủ (Host, User, Password, FromAddress) cho môi trường hiện tại.");
        }
        services.AddSingleton(emailSettings);
        services.AddSingleton<IEmailSender, MailKitEmailSender>();
        services.AddScoped<IGoogleTokenValidator, GoogleTokenValidator>();

        services.AddScoped<ISellerRepository, SellerRepository>();
        services.AddScoped<IShopRepository, ShopRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<ICartRepository, CartRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddSingleton<ILoginAttemptTracker, InMemoryLoginAttemptTracker>();
        services.AddScoped<IWarehouseRepository, WarehouseRepository>();
        services.AddScoped<IInventoryRepository, InventoryRepository>();
        services.AddScoped<IReceiptRepository, ReceiptRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IInventoryIssueRepository, InventoryIssueRepository>();
        services.AddScoped<IShipmentRepository, ShipmentRepository>();
        services.AddScoped<IShippingRateRepository, ShippingRateRepository>();
        services.AddScoped<IReturnRepository, ReturnRepository>();
        services.AddScoped<IRefundRepository, RefundRepository>();
        services.AddScoped<IStockCountRepository, StockCountRepository>();
        services.AddScoped<IStockTransferRepository, StockTransferRepository>();
        services.AddScoped<IDashboardRepository, DashboardRepository>();
        services.AddScoped<IReviewRepository, ReviewRepository>();
        services.AddScoped<IWishlistRepository, WishlistRepository>();
        services.AddScoped<ISettlementRepository, SettlementRepository>();
        services.AddScoped<IPromotionRepository, PromotionRepository>();
        services.AddScoped<IChatRepository, ChatRepository>();
        services.AddScoped<IAiCatalogQueryRepository, AiCatalogQueryRepository>();
        services.AddScoped<IPersonalizationRepository, PersonalizationRepository>();
        services.AddScoped<IWarehouseAnalyticsRepository, WarehouseAnalyticsRepository>();
        services.AddScoped<INotificationRepository, ECommerceWarehouse.Infrastructure.Repositories.Customer.NotificationRepository>();
        services.AddScoped<IUnitOfWork, ECommerceWarehouse.Infrastructure.UnitOfWork.UnitOfWork>();
        services.AddScoped<IAuthService, AuthService>();
        return services;
    }

    private static FileStorageOptions BuildFileStorageOptions(IConfiguration configuration, string? contentRootPath)
    {
        var section = configuration.GetSection(FileStorageOptions.SectionName);
        var uploadRootPath = section[nameof(FileStorageOptions.UploadRootPath)];
        var requestPath = section[nameof(FileStorageOptions.RequestPath)];
        var maxSizeRaw = section[nameof(FileStorageOptions.MaxImageSizeBytes)];

        var normalizedUploadRoot = string.IsNullOrWhiteSpace(uploadRootPath)
            ? "wwwroot/uploads"
            : uploadRootPath.Trim();

        var baseRoot = string.IsNullOrWhiteSpace(contentRootPath)
            ? Directory.GetCurrentDirectory()
            : contentRootPath;

        var resolvedRootPath = Path.IsPathRooted(normalizedUploadRoot)
            ? Path.GetFullPath(normalizedUploadRoot)
            : Path.GetFullPath(Path.Combine(baseRoot, normalizedUploadRoot));

        var maxImageSizeBytes = long.TryParse(maxSizeRaw, out var parsed) && parsed > 0
            ? parsed
            : 5 * 1024 * 1024;

        return new FileStorageOptions
        {
            UploadRootPath = normalizedUploadRoot,
            RequestPath = string.IsNullOrWhiteSpace(requestPath) ? "/uploads" : requestPath.Trim(),
            MaxImageSizeBytes = maxImageSizeBytes,
            ResolvedRootPath = resolvedRootPath
        };
    }

    private static CloudinaryOptions BuildCloudinaryOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection(CloudinaryOptions.SectionName);
        var options = new CloudinaryOptions();

        var cloudName = section[nameof(CloudinaryOptions.CloudName)];
        if (!string.IsNullOrWhiteSpace(cloudName))
            options.CloudName = cloudName.Trim();

        var apiKey = section[nameof(CloudinaryOptions.ApiKey)];
        if (!string.IsNullOrWhiteSpace(apiKey))
            options.ApiKey = apiKey.Trim();

        var apiSecret = section[nameof(CloudinaryOptions.ApiSecret)];
        if (!string.IsNullOrWhiteSpace(apiSecret))
            options.ApiSecret = apiSecret.Trim();

        var folder = section[nameof(CloudinaryOptions.Folder)];
        if (!string.IsNullOrWhiteSpace(folder))
            options.Folder = folder.Trim();

        if (int.TryParse(section[nameof(CloudinaryOptions.TimeoutSeconds)], out var timeout) && timeout > 0)
            options.TimeoutSeconds = timeout;

        return options;
    }

    private static GeminiOptions BuildGeminiOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection(GeminiOptions.SectionName);
        var options = new GeminiOptions();

        if (bool.TryParse(section[nameof(GeminiOptions.Enabled)], out var enabled))
            options.Enabled = enabled;

        var apiKey = section[nameof(GeminiOptions.ApiKey)];
        if (!string.IsNullOrWhiteSpace(apiKey))
            options.ApiKey = apiKey.Trim();

        var model = section[nameof(GeminiOptions.Model)];
        if (!string.IsNullOrWhiteSpace(model))
            options.Model = model.Trim();

        var fallbackModel = section[nameof(GeminiOptions.FallbackModel)];
        if (!string.IsNullOrWhiteSpace(fallbackModel))
            options.FallbackModel = fallbackModel.Trim();

        var baseUrl = section[nameof(GeminiOptions.BaseUrl)];
        if (!string.IsNullOrWhiteSpace(baseUrl))
            options.BaseUrl = baseUrl.Trim();

        if (int.TryParse(section[nameof(GeminiOptions.TimeoutSeconds)], out var timeout) && timeout > 0)
            options.TimeoutSeconds = timeout;

        if (int.TryParse(section[nameof(GeminiOptions.MaxConcurrentRequests)], out var maxConc) && maxConc > 0)
            options.MaxConcurrentRequests = maxConc;

        if (int.TryParse(section[nameof(GeminiOptions.MaxRequestsPerMinuteGlobal)], out var rpm) && rpm >= 0)
            options.MaxRequestsPerMinuteGlobal = rpm;

        if (int.TryParse(section[nameof(GeminiOptions.MaxRequestsPerDayGlobal)], out var rpd) && rpd >= 0)
            options.MaxRequestsPerDayGlobal = rpd;

        return options;
    }

    private static RecommendationOptions BuildRecommendationOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection(RecommendationOptions.SectionName);
        var options = new RecommendationOptions();

        if (double.TryParse(section[nameof(RecommendationOptions.AddToCartWeight)], System.Globalization.CultureInfo.InvariantCulture, out var addToCart))
            options.AddToCartWeight = addToCart;
        if (double.TryParse(section[nameof(RecommendationOptions.ActiveCartBoostWeight)], System.Globalization.CultureInfo.InvariantCulture, out var activeCart))
            options.ActiveCartBoostWeight = activeCart;
        if (double.TryParse(section[nameof(RecommendationOptions.PurchaseWeight)], System.Globalization.CultureInfo.InvariantCulture, out var purchase))
            options.PurchaseWeight = purchase;
        if (double.TryParse(section[nameof(RecommendationOptions.WishlistWeight)], System.Globalization.CultureInfo.InvariantCulture, out var wishlist))
            options.WishlistWeight = wishlist;
        if (double.TryParse(section[nameof(RecommendationOptions.PositiveReviewWeight)], System.Globalization.CultureInfo.InvariantCulture, out var posRev))
            options.PositiveReviewWeight = posRev;
        if (double.TryParse(section[nameof(RecommendationOptions.SearchWeight)], System.Globalization.CultureInfo.InvariantCulture, out var search))
            options.SearchWeight = search;
        if (double.TryParse(section[nameof(RecommendationOptions.ProductViewWeight)], System.Globalization.CultureInfo.InvariantCulture, out var view))
            options.ProductViewWeight = view;
        if (double.TryParse(section[nameof(RecommendationOptions.NegativeReviewPenalty)], System.Globalization.CultureInfo.InvariantCulture, out var negRev))
            options.NegativeReviewPenalty = negRev;
        if (double.TryParse(section[nameof(RecommendationOptions.ProductViewHalfLifeDays)], System.Globalization.CultureInfo.InvariantCulture, out var viewHl) && viewHl > 0)
            options.ProductViewHalfLifeDays = viewHl;
        if (double.TryParse(section[nameof(RecommendationOptions.AddToCartHalfLifeDays)], System.Globalization.CultureInfo.InvariantCulture, out var cartHl) && cartHl > 0)
            options.AddToCartHalfLifeDays = cartHl;
        if (double.TryParse(section[nameof(RecommendationOptions.WishlistHalfLifeDays)], System.Globalization.CultureInfo.InvariantCulture, out var wishHl) && wishHl > 0)
            options.WishlistHalfLifeDays = wishHl;
        if (double.TryParse(section[nameof(RecommendationOptions.PurchaseHalfLifeDays)], System.Globalization.CultureInfo.InvariantCulture, out var purHl) && purHl > 0)
            options.PurchaseHalfLifeDays = purHl;
        if (double.TryParse(section[nameof(RecommendationOptions.ReviewHalfLifeDays)], System.Globalization.CultureInfo.InvariantCulture, out var revHl) && revHl > 0)
            options.ReviewHalfLifeDays = revHl;
        if (int.TryParse(section[nameof(RecommendationOptions.MaxProductsPerShop)], out var maxShop) && maxShop > 0)
            options.MaxProductsPerShop = maxShop;
        if (int.TryParse(section[nameof(RecommendationOptions.MaxProductsPerCategory)], out var maxCat) && maxCat > 0)
            options.MaxProductsPerCategory = maxCat;
        if (int.TryParse(section[nameof(RecommendationOptions.ProfileCacheMinutes)], out var profTtl) && profTtl > 0)
            options.ProfileCacheMinutes = profTtl;
        if (int.TryParse(section[nameof(RecommendationOptions.RecommendationCacheMinutes)], out var recTtl) && recTtl > 0)
            options.RecommendationCacheMinutes = recTtl;
        if (int.TryParse(section[nameof(RecommendationOptions.PopularFallbackCacheMinutes)], out var popTtl) && popTtl > 0)
            options.PopularFallbackCacheMinutes = popTtl;

        return options;
    }

    private static VnPayOptions BuildVnPayOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection(VnPayOptions.SectionName);
        var options = new VnPayOptions();

        if (!string.IsNullOrWhiteSpace(section[nameof(VnPayOptions.TmnCode)]))
            options.TmnCode = section[nameof(VnPayOptions.TmnCode)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(VnPayOptions.HashSecret)]))
            options.HashSecret = section[nameof(VnPayOptions.HashSecret)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(VnPayOptions.BaseUrl)]))
            options.BaseUrl = section[nameof(VnPayOptions.BaseUrl)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(VnPayOptions.ReturnUrl)]))
            options.ReturnUrl = section[nameof(VnPayOptions.ReturnUrl)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(VnPayOptions.Version)]))
            options.Version = section[nameof(VnPayOptions.Version)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(VnPayOptions.Command)]))
            options.Command = section[nameof(VnPayOptions.Command)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(VnPayOptions.CurrCode)]))
            options.CurrCode = section[nameof(VnPayOptions.CurrCode)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(VnPayOptions.Locale)]))
            options.Locale = section[nameof(VnPayOptions.Locale)]!.Trim();

        return options;
    }

    private static SePayOptions BuildSePayOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection(SePayOptions.SectionName);
        var options = new SePayOptions();

        if (!string.IsNullOrWhiteSpace(section[nameof(SePayOptions.BankCode)]))
            options.BankCode = section[nameof(SePayOptions.BankCode)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(SePayOptions.AccountNumber)]))
            options.AccountNumber = section[nameof(SePayOptions.AccountNumber)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(SePayOptions.AccountName)]))
            options.AccountName = section[nameof(SePayOptions.AccountName)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(SePayOptions.WebhookApiKey)]))
            options.WebhookApiKey = section[nameof(SePayOptions.WebhookApiKey)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(SePayOptions.QrBaseUrl)]))
            options.QrBaseUrl = section[nameof(SePayOptions.QrBaseUrl)]!.Trim();
        if (!string.IsNullOrWhiteSpace(section[nameof(SePayOptions.QrTemplate)]))
            options.QrTemplate = section[nameof(SePayOptions.QrTemplate)]!.Trim();

        return options;
    }
}
