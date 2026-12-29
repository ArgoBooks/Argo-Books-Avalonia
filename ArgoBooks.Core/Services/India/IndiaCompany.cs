using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>What an Indian company's own settings say: its GST registration, its scheme, and the turnover lines its rules depend on.</summary>
public static class IndiaCompany
{
    /// <summary>The GST agency's id in the India rules file.</summary>
    public const string GstAgencyId = "in-gst";

    /// <summary>The composition scheme's filing method id in the India rules file.</summary>
    public const string CompositionMethodId = "composition";

    /// <summary>Above this turnover last year, invoices to businesses must be registered on the e-invoice portal first.</summary>
    public const decimal EInvoiceTurnover = 5_00_00_000m;

    public static bool Is(CompanyInfo company) => CraFormat.IsIndia(company.Country);

    public static bool Is(CompanyData? data) => data != null && Is(data.Settings.Company);

    /// <summary>The company's GST registration, or null when it has none.</summary>
    public static TaxRegistration? GstRegistration(CompanyData data) => SalesTaxRegistrations.ForAgency(data, GstAgencyId);

    /// <summary>The company's own GSTIN, or null when it has no GST registration or hasn't typed it.</summary>
    public static string? Gstin(CompanyData data) =>
        GstRegistration(data)?.Number is { Length: > 0 } number ? IndianIds.Clean(number) : null;

    public static bool IsComposition(TaxRegistration registration) => registration.FilingMethodId == CompositionMethodId;

    /// <summary>The digits an HSN code needs: 6 above ₹5 crore of turnover last year, otherwise 4.</summary>
    public static int HsnDigits(CompanyInfo company) => HsnCatalog.RequiredDigits(company.India?.TurnoverLastYear ?? 0);

    /// <summary>Whether last year's turnover puts the company over the e-invoice line, which Argo Books doesn't handle.</summary>
    public static bool OverEInvoiceLine(decimal? turnoverLastYear) => turnoverLastYear > EInvoiceTurnover;

    /// <summary>The year an Indian financial year containing the date starts in: 2026 for any day from 1 April 2026 to 31 March 2027.</summary>
    public static int FinancialYearOf(DateTime date) => date.Month >= 4 ? date.Year : date.Year - 1;

    /// <summary>The LUT ARN that covers an export on the date, or null when none was entered for its financial year.</summary>
    public static string? LutFor(TaxRegistration registration, DateTime date) =>
        registration.India?.Luts?.FirstOrDefault(l => l.Year == FinancialYearOf(date))?.Arn is { Length: > 0 } arn ? arn : null;
}

