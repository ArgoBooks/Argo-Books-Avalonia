using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.Services;

/// <summary>Decides which country's payroll screens a company sees: Canada, the United States, India, South Africa, Singapore or Ireland.</summary>
public static class PayrollCountry
{
    /// <summary>The region for the country in the company's settings.</summary>
    public static PayrollRegion For(CompanyData? data) => PayrollRegions.For(data);

    /// <summary>The region for the open company.</summary>
    public static PayrollRegion For() => For(App.CompanyManager?.CompanyData);

    /// <summary>True for a US company by the country in its settings.</summary>
    public static bool IsUnitedStates(CompanyData? data) => For(data) == PayrollRegion.UnitedStates;

    /// <summary>True for the open company.</summary>
    public static bool IsUnitedStates() => IsUnitedStates(App.CompanyManager?.CompanyData);

    /// <summary>True for a company in India by the country in its settings.</summary>
    public static bool IsIndia(CompanyData? data) => For(data) == PayrollRegion.India;

    /// <summary>True for a company in South Africa by the country in its settings, once South African payroll is released.</summary>
    public static bool IsSouthAfrica(CompanyData? data) => For(data) == PayrollRegion.SouthAfrica;

    /// <summary>True for a company in Singapore by the country in its settings, once Singapore payroll is released.</summary>
    public static bool IsSingapore(CompanyData? data) => For(data) == PayrollRegion.Singapore;

    /// <summary>True for a company in Ireland by the country in its settings, once Irish payroll is released.</summary>
    public static bool IsIreland(CompanyData? data) => For(data) == PayrollRegion.Ireland;
}
