using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.Services;

/// <summary>Decides which country's payroll screens a company sees.</summary>
public static class PayrollCountry
{
    /// <summary>Canada, the United States or India, by the country in the company's settings.</summary>
    public static PayrollRegion For(CompanyData? data) => PayrollRegions.For(data);

    /// <summary>The region for the open company.</summary>
    public static PayrollRegion For() => For(App.CompanyManager?.CompanyData);

    /// <summary>True for a US company by the country in its settings.</summary>
    public static bool IsUnitedStates(CompanyData? data) => For(data) == PayrollRegion.UnitedStates;

    /// <summary>True for the open company.</summary>
    public static bool IsUnitedStates() => IsUnitedStates(App.CompanyManager?.CompanyData);

    /// <summary>True for a company in India by the country in its settings.</summary>
    public static bool IsIndia(CompanyData? data) => For(data) == PayrollRegion.India;
}
