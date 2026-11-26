namespace ratisparapi.Core.Constants;

public static class RoleNames
{
    public const string User = "User";
    public const string Moderator = "Moderator";
    public const string Admin = "Admin";
    public const string SuperAdmin = "SuperAdmin";

    public static readonly string[] All = [User, Moderator, Admin, SuperAdmin];
    public static readonly string[] Staff = [Moderator, Admin, SuperAdmin];
}
