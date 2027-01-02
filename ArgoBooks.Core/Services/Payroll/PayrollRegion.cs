using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Za;

namespace ArgoBooks.Core.Services.Payroll;

/// <summary>Which country's payroll rules, screens and forms a company uses.</summary>
public enum PayrollRegion
{
    Canada,
    UnitedStates,
    India,
    SouthAfrica,
    Singapore,
    Ireland,
    Colombia,
}

/// <summary>Picks a company's payroll region from its country.</summary>
public static class PayrollRegions
{
    /// <summary>The region for a country. A country whose payroll is not built, or not released, gets Canada's, which is where payroll started.</summary>
    public static PayrollRegion For(string? country) => Resolve(country, ZaPayrollRelease.Ready, SgPayrollRelease.Ready, IePayrollRelease.Ready, CoPayrollRelease.Ready);

    public static PayrollRegion For(CompanyData? data) => For(data?.Settings.Company.Country);

    internal static PayrollRegion Resolve(string? country, bool southAfrica, bool singapore, bool ireland = false, bool colombia = false) =>
        CraFormat.IsUnitedStates(country) ? PayrollRegion.UnitedStates
        : CraFormat.IsIndia(country) ? PayrollRegion.India
        : southAfrica && CraFormat.IsSouthAfrica(country) ? PayrollRegion.SouthAfrica
        : singapore && CraFormat.IsSingapore(country) ? PayrollRegion.Singapore
        : ireland && CraFormat.IsIreland(country) ? PayrollRegion.Ireland
        : colombia && CraFormat.IsColombia(country) ? PayrollRegion.Colombia
        : PayrollRegion.Canada;
}
