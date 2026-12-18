using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.Services;

/// <summary>Decides which country's payroll screens a company sees.</summary>
public static class PayrollCountry
{
    /// <summary>True for a US company by the country in its settings.</summary>
    public static bool IsUnitedStates(CompanyData? data) =>
        CraFormat.IsUnitedStates(data?.Settings.Company.Country);

    /// <summary>True for the open company.</summary>
    public static bool IsUnitedStates() => IsUnitedStates(App.CompanyManager?.CompanyData);
}
