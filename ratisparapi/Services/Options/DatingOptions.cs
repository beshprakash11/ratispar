using System.ComponentModel.DataAnnotations;

namespace ratisparapi.Application.Options;

public sealed class DatingOptions
{
    public const string Section = "DatingPreferences";
    [Range(1, 50)] public int MaxInterests { get; set; } = 10;
    [Range(1, 10)] public int MaxPrompts { get; set; } = 3;
    [Range(1, 20)] public int MaxLanguages { get; set; } = 5;
    [Range(1, 20000)] public int MaxDistanceKm { get; set; } = 500;
    [Range(1, 20000)] public int DefaultMaxDistanceKm { get; set; } = 50;
    /// <summary>Passed profiles may reappear after this many days. Liked/super-liked profiles never reappear.</summary>
    [Range(0, 3650)] public int RediscoveryPassDays { get; set; } = 30;
    [Range(0, 3600)] public int LocationUpdateMinIntervalSeconds { get; set; } = 30;
    /// <summary>Public location precision: grid cell size in degrees (~1.1 km per 0.01°).</summary>
    [Range(0.001, 1.0)] public double PublicLocationGridDegrees { get; set; } = 0.01;
    [Range(1, 90)] public int RecentlyActiveDays { get; set; } = 7;
    /// <summary>Weights (percentage points) per completed profile element. Need not sum to 100; the result is scaled to 0–100.</summary>
    public Dictionary<string, int> ProfileCompletionWeights { get; set; } = new()
    {
        ["photo"] = 25, ["threePhotos"] = 10, ["bio"] = 15, ["interests"] = 10, ["prompt"] = 10,
        ["occupation"] = 5, ["education"] = 5, ["height"] = 5, ["relationshipGoal"] = 5, ["languages"] = 5, ["lifestyle"] = 5
    };
}

/// <summary>
/// Discovery ranking weights. The resulting score is a configurable ordering heuristic, not a measure of romantic compatibility.
/// </summary>
public sealed class MatchingAlgorithmOptions
{
    public const string Section = "MatchingAlgorithm";
    [Range(0, 1)] public double SharedInterestsWeight { get; set; } = 0.35;
    [Range(0, 1)] public double ProximityWeight { get; set; } = 0.25;
    [Range(0, 1)] public double RelationshipGoalWeight { get; set; } = 0.20;
    [Range(0, 1)] public double RecentActivityWeight { get; set; } = 0.15;
    [Range(0, 1)] public double ProfileCompletenessWeight { get; set; } = 0.05;
    /// <summary>Activity score decays linearly to zero over this many hours.</summary>
    [Range(1, 8760)] public int ActivityWindowHours { get; set; } = 336;
    /// <summary>Distance at which the proximity score reaches zero in global discovery.</summary>
    [Range(1, 20000)] public int GlobalDistanceNormalizationKm { get; set; } = 2000;
    /// <summary>Added to the score of profiles with an active boost.</summary>
    [Range(0, 1)] public double BoostBonus { get; set; } = 0.25;

    public double TotalWeight => SharedInterestsWeight + ProximityWeight + RelationshipGoalWeight + RecentActivityWeight + ProfileCompletenessWeight;
}

public sealed class PrivacyOptions
{
    public const string Section = "Privacy";
    [Range(0, 365)] public int AccountDeletionGraceDays { get; set; } = 30;
    [Range(1, 30)] public int DataExportLinkValidDays { get; set; } = 7;
}
