namespace ArgoBooks.Core.Services;

/// <summary>
/// Decides when a licence check's answer carries a plan, or an AppSumo flag, that should replace the stored one.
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
}
