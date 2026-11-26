namespace ratisparapi.Core.Enums;

public enum Gender { Unspecified = 0, Man = 1, Woman = 2, NonBinary = 3, Other = 4 }

public enum RelationshipGoal
{
    Unspecified = 0, LongTerm = 1, LongTermOpenToShort = 2, ShortTermOpenToLong = 3,
    ShortTerm = 4, Friendship = 5, StillFiguringOut = 6
}

/// <summary>Used for smoking, drinking and exercise habits.</summary>
public enum LifestyleFrequency { Unspecified = 0, Never = 1, Rarely = 2, Socially = 3, Often = 4, Daily = 5 }

public enum PetPreference { Unspecified = 0, HasDog = 1, HasCat = 2, HasOtherPets = 3, NoPets = 4, WantsPets = 5, Allergic = 6 }

public enum FamilyPlans { Unspecified = 0, WantChildren = 1, DontWantChildren = 2, HaveChildren = 3, OpenToChildren = 4, NotSure = 5 }

public enum AccountStatus
{
    Active = 0, Deactivated = 1, Suspended = 2, Banned = 3, PendingDeletion = 4, Deleted = 5
}

public enum ProfileVisibility { Visible = 0, Hidden = 1 }

public enum DistanceUnit { Kilometers = 0, Miles = 1 }
