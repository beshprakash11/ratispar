using Microsoft.EntityFrameworkCore;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence.Seed;

/// <summary>Insert-if-missing seed data. Never overwrites values an administrator has changed.</summary>
public static class ReferenceDataSeeder
{
    public static async Task SeedAsync(AppDbContext db, CancellationToken ct)
    {
        await SeedInterestsAsync(db, ct);
        await SeedLanguagesAsync(db, ct);
        await SeedPromptsAsync(db, ct);
        await SeedPlansAsync(db, ct);
        await SeedFlagsAsync(db, ct);
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedInterestsAsync(AppDbContext db, CancellationToken ct)
    {
        (string Name, string Category, string Emoji)[] items =
        [
            ("Hiking", "Outdoors", "🥾"), ("Camping", "Outdoors", "🏕️"), ("Cycling", "Sports", "🚴"), ("Running", "Sports", "🏃"),
            ("Yoga", "Wellness", "🧘"), ("Gym", "Sports", "🏋️"), ("Swimming", "Sports", "🏊"), ("Football", "Sports", "⚽"),
            ("Travel", "Lifestyle", "✈️"), ("Cooking", "Food", "🍳"), ("Baking", "Food", "🧁"), ("Coffee", "Food", "☕"),
            ("Wine", "Food", "🍷"), ("Vegan", "Food", "🥗"), ("Music", "Arts", "🎵"), ("Concerts", "Arts", "🎤"),
            ("Movies", "Arts", "🎬"), ("Reading", "Arts", "📚"), ("Photography", "Arts", "📷"), ("Art", "Arts", "🎨"),
            ("Dancing", "Arts", "💃"), ("Gaming", "Tech", "🎮"), ("Technology", "Tech", "💻"), ("Board games", "Social", "🎲"),
            ("Pets", "Lifestyle", "🐾"), ("Dogs", "Lifestyle", "🐶"), ("Cats", "Lifestyle", "🐱"), ("Fashion", "Lifestyle", "👗"),
            ("Volunteering", "Social", "🤝"), ("Languages", "Learning", "🗣️"), ("Science", "Learning", "🔬"), ("Meditation", "Wellness", "🕯️")
        ];
        var existing = await db.Interests.Select(i => i.Name).ToListAsync(ct);
        var order = existing.Count;
        foreach (var (name, category, emoji) in items.Where(i => !existing.Contains(i.Name)))
            db.Interests.Add(new Interests { Name = name, Category = category, Emoji = emoji, SortOrder = order++ });
    }

    private static async Task SeedLanguagesAsync(AppDbContext db, CancellationToken ct)
    {
        (string Code, string Name)[] items =
        [
            ("en", "English"), ("de", "German"), ("fr", "French"), ("es", "Spanish"), ("it", "Italian"), ("pt", "Portuguese"),
            ("nl", "Dutch"), ("pl", "Polish"), ("tr", "Turkish"), ("ru", "Russian"), ("uk", "Ukrainian"), ("ar", "Arabic"),
            ("hi", "Hindi"), ("ne", "Nepali"), ("bn", "Bengali"), ("ur", "Urdu"), ("zh", "Chinese"), ("ja", "Japanese"),
            ("ko", "Korean"), ("sv", "Swedish"), ("da", "Danish"), ("no", "Norwegian"), ("fi", "Finnish"), ("el", "Greek")
        ];
        var existing = await db.Languages.Select(l => l.Code).ToListAsync(ct);
        foreach (var (code, name) in items.Where(i => !existing.Contains(i.Code)))
            db.Languages.Add(new Languages { Code = code, Name = name });
    }

    private static async Task SeedPromptsAsync(AppDbContext db, CancellationToken ct)
    {
        string[] prompts =
        [
            "My ideal Sunday looks like…", "The way to win me over is…", "I'm looking for someone who…",
            "A random fact I love is…", "My most irrational fear is…", "Two truths and a lie…",
            "I geek out on…", "The best trip I've taken was…", "My simple pleasures are…", "We'll get along if…"
        ];
        var existing = await db.ProfilePrompts.Select(p => p.Text).ToListAsync(ct);
        var order = existing.Count;
        foreach (var text in prompts.Where(p => !existing.Contains(p)))
            db.ProfilePrompts.Add(new ProfilePrompts { Text = text, SortOrder = order++ });
    }

    private static async Task SeedPlansAsync(AppDbContext db, CancellationToken ct)
    {
        if (await db.SubscriptionPlans.AnyAsync(ct)) return;

        // Starting values only; administrators manage plans, prices and limits through the admin API.
        SubscriptionPlans Plan(string code, string name, int rank, decimal price, bool isDefault, params (string Key, bool Enabled, int? Limit)[] features)
        {
            var plan = new SubscriptionPlans { Code = code, Name = name, Rank = rank, PriceAmount = price, Currency = "EUR", IsDefault = isDefault };
            foreach (var (key, enabled, limit) in features)
                plan.Features.Add(new PlanFeatures { FeatureKey = key, IsEnabled = enabled, Limit = limit });
            return plan;
        }

        db.SubscriptionPlans.AddRange(
            Plan("free", "Free", 0, 0m, true,
                (FeatureKeys.DailyLikes, true, 50), (FeatureKeys.DailySuperLikes, true, 1), (FeatureKeys.Rewind, false, null),
                (FeatureKeys.AdvancedFilters, false, null), (FeatureKeys.GlobalDiscovery, false, null), (FeatureKeys.SeeWhoLikesYou, false, null),
                (FeatureKeys.MonthlyBoosts, false, 0), (FeatureKeys.Incognito, false, null), (FeatureKeys.ReadReceiptsControl, false, null)),
            Plan("plus", "Plus", 10, 9.99m, false,
                (FeatureKeys.DailyLikes, true, null), (FeatureKeys.DailySuperLikes, true, 5), (FeatureKeys.Rewind, true, null),
                (FeatureKeys.AdvancedFilters, true, null), (FeatureKeys.GlobalDiscovery, true, null), (FeatureKeys.SeeWhoLikesYou, false, null),
                (FeatureKeys.MonthlyBoosts, false, 0), (FeatureKeys.Incognito, false, null), (FeatureKeys.ReadReceiptsControl, true, null)),
            Plan("gold", "Gold", 20, 19.99m, false,
                (FeatureKeys.DailyLikes, true, null), (FeatureKeys.DailySuperLikes, true, 5), (FeatureKeys.Rewind, true, null),
                (FeatureKeys.AdvancedFilters, true, null), (FeatureKeys.GlobalDiscovery, true, null), (FeatureKeys.SeeWhoLikesYou, true, null),
                (FeatureKeys.MonthlyBoosts, true, 1), (FeatureKeys.Incognito, true, null), (FeatureKeys.ReadReceiptsControl, true, null)));
    }

    private static async Task SeedFlagsAsync(AppDbContext db, CancellationToken ct)
    {
        (string Key, bool Enabled, string Description)[] flags =
        [
            ("registration.enabled", true, "Allow new account registrations"),
            ("calls.enabled", true, "Allow live audio/video calls between matches"),
            ("chat.media.enabled", true, "Allow photo, video and audio messages"),
            ("discovery.global.enabled", true, "Allow global discovery for entitled users")
        ];
        var existing = await db.FeatureFlags.Select(f => f.Key).ToListAsync(ct);
        foreach (var (key, enabled, description) in flags.Where(f => !existing.Contains(f.Key)))
            db.FeatureFlags.Add(new FeatureFlags { Key = key, IsEnabled = enabled, Description = description, UpdatedAt = DateTime.UtcNow });
    }
}
