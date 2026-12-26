namespace ArgoBooks.Core.Services;

/// <summary>
/// Decides when a licence check's answer carries a plan that should replace the stored one.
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
}
