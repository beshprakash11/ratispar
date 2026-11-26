namespace ratisparapi.Web;

public static class Policies
{
    public const string Staff = "Staff";
    public const string Admin = "Admin";
    public const string SuperAdmin = "SuperAdmin";
}

public static class RateLimitPolicies
{
    public const string Auth = "auth";
    public const string Messages = "messages";
    public const string Likes = "likes";
    public const string Uploads = "uploads";
    public const string Reports = "reports";
}

public sealed class RateLimitingOptions
{
    public const string Section = "RateLimiting";
    public bool Enabled { get; set; } = true;
    public int GlobalPerMinute { get; set; } = 300;
    public int AuthPerMinute { get; set; } = 10;
    public int MessagesPerMinute { get; set; } = 60;
    public int LikesPerMinute { get; set; } = 120;
    public int UploadsPerHour { get; set; } = 60;
    public int ReportsPerHour { get; set; } = 20;
}

public sealed class CorsSettings
{
    public const string Section = "Cors";
    public string[] AllowedOrigins { get; set; } = [];
}
