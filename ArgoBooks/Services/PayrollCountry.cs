using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Us;

namespace ArgoBooks.Services;

/// <summary>Decides which country's payroll screens a company sees.</summary>
public static class PayrollCountry
{
    /// <summary>True for a US company while the unfinished US payroll screens are switched on.</summary>
    public static bool IsUnitedStates(CompanyData? data) =>
        PayrollPreview.Enabled && CraFormat.IsUnitedStates(data?.Settings.Company.Country);

    /// <summary>True for the open company.</summary>
    public static bool IsUnitedStates() => IsUnitedStates(App.CompanyManager?.CompanyData);
}
