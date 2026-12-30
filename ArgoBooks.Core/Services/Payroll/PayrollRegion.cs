using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Payroll;

/// <summary>Which country's payroll rules, screens and forms a company uses.</summary>
public enum PayrollRegion
{
    Canada,
    UnitedStates,
    India,
}

/// <summary>Picks a company's payroll region from its country.</summary>
public static class PayrollRegions
{
    /// <summary>The region for a country. A country with no payroll of its own gets Canada's, which is where payroll started.</summary>
    public static PayrollRegion For(string? country) =>
        CraFormat.IsUnitedStates(country) ? PayrollRegion.UnitedStates
        : CraFormat.IsIndia(country) ? PayrollRegion.India
        : PayrollRegion.Canada;

    public static PayrollRegion For(CompanyData? data) => For(data?.Settings.Company.Country);
}
