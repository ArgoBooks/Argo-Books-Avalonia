using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Decides whether a plan unlocks payroll for a company.
/// </summary>
public static class PayrollAccess
{
    public static bool Allows(PlanTier tier, bool trialActive, string? companyCountry)
    {
        if (trialActive)
            return true;

        return tier switch
        {
            PlanTier.PremiumPayroll => true,
            PlanTier.PremiumPayrollCanada => CraFormat.IsCanada(companyCountry),
            _ => false
        };
    }
}
