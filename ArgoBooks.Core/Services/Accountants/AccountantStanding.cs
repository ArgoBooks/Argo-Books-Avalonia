namespace ArgoBooks.Core.Services.Accountants;

/// <summary>Where an accountant's application stands with Argo.</summary>
public enum AccountantStanding
{
    /// <summary>Applied and waiting for the membership check; accountant mode already works.</summary>
    Pending,

    /// <summary>Membership checked: the practice's books get Premium, and the listing and reward are on.</summary>
    Verified,

    /// <summary>Turned down; accountant mode keeps working for 30 days so work in progress can go back.</summary>
    Declined
}

/// <summary>The level a verified accountant reaches by the number of their clients who pay for Premium.</summary>
public enum AccountantLevel
{
    Verified,
    Silver,
    Gold
}

/// <summary>Reads and writes the standing and level the website sends.</summary>
public static class AccountantStandings
{
    /// <summary>The standing in a server answer; anything unrecognised is pending, which grants nothing beyond accountant mode.</summary>
    public static AccountantStanding FromServer(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "verified" or "approved" => AccountantStanding.Verified,
        "declined" or "rejected" => AccountantStanding.Declined,
        _ => AccountantStanding.Pending
    };

    public static string ToServer(AccountantStanding standing) => standing switch
    {
        AccountantStanding.Verified => "verified",
        AccountantStanding.Declined => "declined",
        _ => "pending"
    };

    /// <summary>The paying clients that reach Silver.</summary>
    public const int SilverClients = 5;

    /// <summary>The paying clients that reach Gold.</summary>
    public const int GoldClients = 20;

    /// <summary>The level for a number of paying clients: Silver at 5, Gold at 20.</summary>
    public static AccountantLevel LevelFor(int payingClients) =>
        payingClients >= GoldClients ? AccountantLevel.Gold
        : payingClients >= SilverClients ? AccountantLevel.Silver
        : AccountantLevel.Verified;

    /// <summary>The paying clients the next level needs, or null at Gold.</summary>
    public static int? NextLevelClients(AccountantLevel level) => level switch
    {
        AccountantLevel.Verified => SilverClients,
        AccountantLevel.Silver => GoldClients,
        _ => null
    };
}
