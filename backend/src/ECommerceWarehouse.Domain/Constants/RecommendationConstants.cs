namespace ECommerceWarehouse.Domain.Constants;

public static class BehaviorEventTypes
{
    public const string ViewProduct = "ViewProduct";
    public const string Search = "Search";
    public const string ClickRecommendation = "ClickRecommendation";
    public const string AddToCart = "AddToCart";
    public const string AddWishlist = "AddWishlist";
    public const string RecommendationImpression = "RecommendationImpression";
    public const string PurchaseFromRecommendation = "PurchaseFromRecommendation";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ViewProduct,
        Search,
        ClickRecommendation,
        AddToCart,
        AddWishlist,
        RecommendationImpression,
        PurchaseFromRecommendation
    };

    public static readonly IReadOnlySet<string> ClientTrackable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ViewProduct,
        Search,
        ClickRecommendation,
        AddToCart,
        AddWishlist,
        RecommendationImpression
    };
}

public static class RecommendationSources
{
    public const string ForYou = "for_you";
    public const string Related = "related";
    public const string FrequentlyBoughtTogether = "frequently_bought_together";
    public const string SmartCart = "smart_cart";
    public const string Chatbot = "chatbot";
    public const string PersonalizedSearch = "personalized_search";
    public const string RecentlyViewed = "recently_viewed";
    public const string PopularFallback = "popular_fallback";

    public static readonly IReadOnlySet<string> Valid = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ForYou,
        Related,
        FrequentlyBoughtTogether,
        SmartCart,
        Chatbot,
        PersonalizedSearch,
        RecentlyViewed,
        PopularFallback
    };
}
