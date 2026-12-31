namespace ArgoBooks.Core.Models;

/// <summary>
/// The plan a licence belongs to.
/// </summary>
public enum PlanTier
{
    Free,
    Premium,
    PremiumPayroll,
    PremiumPayrollCanada,

    /// <summary>The free licence for accountants and bookkeepers, whose Premium depends on which company is open.</summary>
    Accountant
}
