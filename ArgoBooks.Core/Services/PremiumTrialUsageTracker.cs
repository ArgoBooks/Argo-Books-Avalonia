using ArgoBooks.Core.Models;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.Core.Services;

/// <summary>A Premium feature counted while the trial runs.</summary>
public enum PremiumTrialUse
{
    PayrollRun,
    InsightsOpened,
    ApiKeyCreated,
    BiometricSignInTurnedOn,
    ReceiptScanned
}

/// <summary>One kind of use and how many times it happened.</summary>
public readonly record struct PremiumTrialUseCount(PremiumTrialUse Use, int Count);

/// <summary>
/// Keeps the counts in <see cref="PremiumTrialUsage"/> and picks the ones worth naming back to the user.
/// </summary>
public static class PremiumTrialUsageTracker
{
    public const int MaxNamed = 3;

    /// <summary>The use a tracked feature event stands for, or null when it is not one the trial counts.</summary>
    public static PremiumTrialUse? UseFor(FeatureName feature) => feature switch
    {
        FeatureName.PayRunApproved => PremiumTrialUse.PayrollRun,
        FeatureName.ReceiptScanSaved => PremiumTrialUse.ReceiptScanned,
        _ => null
    };

    /// <summary>The use opening a page stands for, or null when the page is not one the trial counts.</summary>
    public static PremiumTrialUse? UseForPage(string? pageName) =>
        pageName == "Insights" ? PremiumTrialUse.InsightsOpened : null;

    public static void Record(PremiumTrialUsage usage, PremiumTrialUse use)
    {
        switch (use)
        {
            case PremiumTrialUse.PayrollRun:
                usage.PayrollRuns++;
                break;
            case PremiumTrialUse.InsightsOpened:
                usage.InsightsOpens++;
                break;
            case PremiumTrialUse.ApiKeyCreated:
                usage.ApiKeysCreated++;
                break;
            case PremiumTrialUse.BiometricSignInTurnedOn:
                usage.BiometricSignInTurnedOn = true;
                break;
            case PremiumTrialUse.ReceiptScanned:
                usage.ReceiptsScanned++;
                break;
        }
    }

    /// <summary>Whether anything only Premium unlocks was used. Scanning alone does not count, since the free plan scans too.</summary>
    public static bool UsedPremium(PremiumTrialUsage usage) =>
        usage.PayrollRuns > 0 || usage.InsightsOpens > 0 || usage.ApiKeysCreated > 0 || usage.BiometricSignInTurnedOn;

    /// <summary>
    /// Up to three uses to name, Premium-only ones first, or none when nothing only Premium unlocks was used.
    /// </summary>
    public static IReadOnlyList<PremiumTrialUseCount> Named(PremiumTrialUsage usage)
    {
        if (!UsedPremium(usage))
            return [];

        PremiumTrialUseCount[] all =
        [
            new(PremiumTrialUse.PayrollRun, usage.PayrollRuns),
            new(PremiumTrialUse.InsightsOpened, usage.InsightsOpens),
            new(PremiumTrialUse.ApiKeyCreated, usage.ApiKeysCreated),
            new(PremiumTrialUse.BiometricSignInTurnedOn, usage.BiometricSignInTurnedOn ? 1 : 0),
            new(PremiumTrialUse.ReceiptScanned, usage.ReceiptsScanned)
        ];
        return all.Where(u => u.Count > 0).Take(MaxNamed).ToList();
    }

    /// <summary>Whether the trial is in the last days the dashboard points out.</summary>
    public static bool IsEndingSoon(int daysLeft) => daysLeft is > 0 and <= 3;
}
