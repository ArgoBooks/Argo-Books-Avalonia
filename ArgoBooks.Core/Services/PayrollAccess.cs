using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Za;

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

    /// <summary>Whether the app runs payroll for a company in this country at all, on any plan.</summary>
    public static bool CoversCountry(string? companyCountry) =>
        CraFormat.IsCanada(companyCountry) || CraFormat.IsUnitedStates(companyCountry) || CraFormat.IsIndia(companyCountry)
        || (ZaPayrollRelease.Ready && CraFormat.IsSouthAfrica(companyCountry))
        || (SgPayrollRelease.Ready && CraFormat.IsSingapore(companyCountry))
        || (IePayrollRelease.Ready && CraFormat.IsIreland(companyCountry))
        || (Payroll.Co.CoPayrollRelease.Ready && CraFormat.IsColombia(companyCountry));

    /// <summary>The country payroll access goes by: a company with no country that already runs Canadian payroll counts as Canadian, as payroll itself treats it.</summary>
    public static string? CountryFor(CompanyData? data) => CountryFor(data?.Settings.Company.Country, data);

    /// <summary>The same, with the country taken from settings that may not be saved to the company yet.</summary>
    public static string? CountryFor(string? country, CompanyData? data)
    {
        if (!string.IsNullOrWhiteSpace(country) || data == null)
            return country;

        bool runsCanadianPayroll = data.Employees.Any(e => e.Us == null && e.India == null && e.Za == null && e.Sg == null && e.Ie == null && e.Co == null)
                                   || data.PayRuns.Any(r => r.Lines.Any(l => l.Us == null && l.India == null && l.Za == null && l.Sg == null && l.Ie == null && l.Co == null));
        return runsCanadianPayroll ? "Canada" : country;
    }

    /// <summary>True for the Canadian payroll plan in another country that has payroll, which the full payroll plan would unlock.</summary>
    public static bool CoversCanadaOnly(PlanTier tier, bool trialActive, string? country) =>
        tier == PlanTier.PremiumPayrollCanada && !trialActive && !CraFormat.IsCanada(country) && CoversCountry(country);
}
