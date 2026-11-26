namespace ratisparapi.Core.Constants;

/// <summary>
/// Stable keys for entitlements. Limits and availability per plan live in the database (PlanFeatures),
/// never in code.
/// </summary>
public static class FeatureKeys
{
    public const string DailyLikes = "likes.daily";
    public const string DailySuperLikes = "superlikes.daily";
    public const string Rewind = "rewind";
    public const string AdvancedFilters = "discovery.advanced_filters";
    public const string GlobalDiscovery = "discovery.global";
    public const string SeeWhoLikesYou = "likes.see_who_likes_you";
    public const string MonthlyBoosts = "boosts.monthly";
    public const string Incognito = "profile.incognito";
    public const string ReadReceiptsControl = "chat.read_receipts_control";

    public static readonly string[] All =
        [DailyLikes, DailySuperLikes, Rewind, AdvancedFilters, GlobalDiscovery, SeeWhoLikesYou, MonthlyBoosts, Incognito, ReadReceiptsControl];
}
