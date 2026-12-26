using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Converts between plan tiers and the plan strings the website and Shopify answers carry.
/// </summary>
public static class PlanTiers
{
    /// <summary>Maps a server plan string to a tier; anything unrecognised is plain Premium.</summary>
    public static PlanTier FromServer(string? plan) => plan switch
    {
        "premium_payroll" or "premium-payroll" => PlanTier.PremiumPayroll,
        "premium_payroll_ca" => PlanTier.PremiumPayrollCanada,
        _ => PlanTier.Premium
    };

    /// <summary>The plan string the server uses for a tier, or null for Free.</summary>
    public static string? ToServer(PlanTier tier) => tier switch
    {
        PlanTier.Premium => "premium",
        PlanTier.PremiumPayroll => "premium_payroll",
        PlanTier.PremiumPayrollCanada => "premium_payroll_ca",
        _ => null
    };
}
