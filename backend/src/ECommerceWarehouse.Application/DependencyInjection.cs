using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Application.Services;
using ECommerceWarehouse.Application.Services.AI;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ECommerceWarehouse.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(new FileStorageOptions());
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddScoped<IApprovedSellerResolver, ApprovedSellerResolver>();
        services.AddScoped<ISellerService, SellerService>();
        services.AddScoped<IShopService, ShopService>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<ISellerMediaService, SellerMediaService>();
        services.AddScoped<ISellerProductService, SellerProductService>();
        services.AddScoped<IAdminProductService, AdminProductService>();
        services.AddScoped<ICatalogProductService, CatalogProductService>();
        services.AddScoped<ICartService, CartService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IUserAddressService, UserAddressService>();
        services.AddScoped<IAdminUserService, AdminUserService>();
        services.AddScoped<IInventoryLedgerService, InventoryLedgerService>();
        services.AddScoped<IWarehouseService, WarehouseService>();
        services.AddScoped<IReceiptService, ReceiptService>();
        services.AddScoped<IOrderService, OrderService>();
        services.AddScoped<ISellerOrderService, SellerOrderService>();
        services.AddScoped<IIssueService, IssueService>();
        services.AddScoped<ITrackingPositionService, TrackingPositionService>();
        services.AddScoped<ITrackingEventWriter, TrackingEventWriter>();
        services.AddScoped<IShipmentService, ShipmentService>();
        services.AddScoped<IShippingRateService, ShippingRateService>();
        services.AddScoped<IReturnService, ReturnService>();
        services.AddScoped<IRefundService, RefundService>();
        services.AddScoped<IStockCountService, StockCountService>();
        services.AddScoped<IStockTransferService, StockTransferService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IReviewService, ReviewService>();
        services.AddScoped<IWishlistService, WishlistService>();
        services.AddScoped<INotificationRealtimeBuffer, NotificationRealtimeBuffer>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<ISettlementService, SettlementService>();
        services.AddScoped<IPromotionService, PromotionService>();
        services.AddScoped<IChatService, ChatService>();

        // AI & Thuật toán thông minh 0-token
        services.AddScoped<ISellerProductAiService, SellerProductAiService>();
        services.AddScoped<IAdminProductModerationAiService, AdminProductModerationAiService>();
        services.AddScoped<IStorefrontChatService, StorefrontChatService>();
        services.AddScoped<IProductRecommendationService, ProductRecommendationService>();
        services.AddScoped<IWarehouseIntelligenceService, WarehouseIntelligenceService>();

        // AI Cá nhân hóa & Customer Intelligence
        services.AddScoped<IUserTasteProfileService, UserTasteProfileService>();
        services.AddScoped<IPersonalizedRecommendationService, PersonalizedRecommendationService>();
        services.AddScoped<IBehaviorTrackingService, BehaviorTrackingService>();
        services.AddScoped<ICustomerIntelligenceService, CustomerIntelligenceService>();
        return services;
    }
}

