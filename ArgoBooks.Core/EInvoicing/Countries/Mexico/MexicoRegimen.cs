using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>The régimen fiscal a Mexican company starts under, which follows its business type until the owner picks one.</summary>
public static class MexicoRegimen
{
    /// <summary>General de Ley Personas Morales, for companies and civil societies (LISR article 7).</summary>
    public const string Company = "601";

    /// <summary>Personas Morales con Fines no Lucrativos, for associations and private assistance institutions (LISR article 79).</summary>
    public const string NonProfit = "603";

    /// <summary>Personas Físicas con Actividades Empresariales y Profesionales (LISR article 100); RESICO (626) is one a person opts into.</summary>
    public const string Person = "612";

    /// <summary>The régimen a business of this type usually starts under, or null for a type that says nothing about it.</summary>
    public static string? DefaultFor(string? businessType)
    {
        if (BusinessTypes.Is(businessType, CompanyInfo.SoleProprietorship))
            return Person;
        if (BusinessTypes.Is(businessType, CompanyInfo.NonProfit) || BusinessTypes.Is(businessType, CompanyInfo.Charity))
            return NonProfit;
        string[] companies =
        [
            CompanyInfo.Partnership, CompanyInfo.LimitedCompany, CompanyInfo.Corporation, CompanyInfo.Llc, CompanyInfo.SCorporation,
            CompanyInfo.CCorporation, CompanyInfo.CoOperative, CompanyInfo.Llp
        ];
        return companies.Any(type => BusinessTypes.Is(businessType, type)) ? Company : null;
    }

    /// <summary>Gives a Mexican company the régimen for its business type unless the owner picked one, making its Mexican settings if it has none.</summary>
    public static void Follow(CompanyData data)
    {
        if (EInvoiceCountries.Of(data) != EInvoiceCountry.Mexico)
            return;
        var mexico = (data.Settings.EInvoicing ??= new EInvoicingSettings()).Mexico ??= new MexicoEInvoiceSettings();
        if (!mexico.RegimenChosen && DefaultFor(data.Settings.Company.BusinessType) is { } regimen)
            mexico.RegimenFiscal = regimen;
    }

    /// <summary>The company's régimen now, or null when it has no Mexican settings, for undoing an edit that moved it.</summary>
    public static string? Current(CompanyData data) => data.Settings.EInvoicing?.Mexico?.RegimenFiscal;

    /// <summary>Puts back a régimen read with <see cref="Current"/>.</summary>
    public static void Restore(CompanyData data, string? regimen)
    {
        if (regimen != null && data.Settings.EInvoicing?.Mexico is { } mexico)
            mexico.RegimenFiscal = regimen;
    }
}
