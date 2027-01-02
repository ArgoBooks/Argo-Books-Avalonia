using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Accountants;

/// <summary>Decides which plan a company gets under the free accountant licence: Premium for the verified practice's books, and the client's own plan for a client's.</summary>
public static class AccountantPlan
{
    /// <summary>The tier the open company's features go by.</summary>
    /// <param name="isPracticeBooks">Whether the open company is the one the accountant marked as their practice.</param>
    /// <param name="clientPlan">The plan string the client's Premium gives this company, or null when nothing covers it.</param>
    public static PlanTier ForCompany(AccountantStanding standing, bool isPracticeBooks, string? clientPlan)
    {
        if (isPracticeBooks && standing == AccountantStanding.Verified)
            return PlanTier.Premium;

        if (string.IsNullOrEmpty(clientPlan))
            return PlanTier.Free;

        // A client's plan can never pass on the accountant licence itself, which would make every file Premium.
        var tier = PlanTiers.FromServer(clientPlan);
        return tier == PlanTier.Accountant ? PlanTier.Free : tier;
    }

    /// <summary>The plan the client's Premium gives the company on <paramref name="nowUtc"/>: a plan pass in the file, else the client's key attached to its row, while in date.</summary>
    public static string? ClientPlan(CompanyData data, AccountantClient? row, DateTime nowUtc, IPlanPassReader? passes = null)
    {
        if ((passes ?? PlanPasses.Reader).ValidPlan(data, nowUtc) is { Length: > 0 } passPlan)
            return passPlan;

        return row is { Plan.Length: > 0, PlanValidUntil: { } until } && until >= nowUtc ? row.Plan : null;
    }

    /// <summary>Whether the company is the practice's own books: matched by its ID when both have one, otherwise by where the file is.</summary>
    public static bool IsPracticeBooks(AccountantState state, string? companyId, string? filePath)
    {
        if (!string.IsNullOrEmpty(state.PracticeCompanyId) && !string.IsNullOrEmpty(companyId))
            return string.Equals(state.PracticeCompanyId, companyId, StringComparison.Ordinal);

        return !string.IsNullOrEmpty(state.PracticeFilePath) && !string.IsNullOrEmpty(filePath)
               && AccountantClientList.SamePath(state.PracticeFilePath, filePath);
    }
}
