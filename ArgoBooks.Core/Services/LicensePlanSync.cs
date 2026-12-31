namespace ArgoBooks.Core.Services;

/// <summary>
/// Decides when a licence check's answer carries a plan, AppSumo flag or partner name that should replace the stored one.
/// </summary>
public static class LicensePlanSync
{
    /// <summary>The answer's plan when the check passed with a plan that differs from the stored one; otherwise null.</summary>
    public static string? PlanToStore(string? storedPlan, LicenseValidationResult result)
    {
        if (result.Status != LicenseValidationStatus.Valid || string.IsNullOrEmpty(result.Plan))
            return null;

        return result.Plan == storedPlan ? null : result.Plan;
    }

    /// <summary>Whether the key is from AppSumo, when the check passed and says otherwise than what is stored; otherwise null.</summary>
    public static bool? AppSumoToStore(bool storedAppSumo, LicenseValidationResult result) =>
        result.Status == LicenseValidationStatus.Valid && result.IsAppSumo != storedAppSumo ? result.IsAppSumo : null;

    /// <summary>Whether a passed check names a different partner than the stored one, where no name clears it.</summary>
    public static bool PartnerNameChanged(string? storedPartnerName, LicenseValidationResult result) =>
        result.Status == LicenseValidationStatus.Valid
        && NormalizePartnerName(result.PartnerName) != NormalizePartnerName(storedPartnerName);

    /// <summary>The partner name trimmed, or null when it is missing or blank.</summary>
    public static string? NormalizePartnerName(string? partnerName) =>
        string.IsNullOrWhiteSpace(partnerName) ? null : partnerName.Trim();
}
