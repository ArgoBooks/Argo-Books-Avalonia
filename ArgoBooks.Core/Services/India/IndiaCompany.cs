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
    public const string GstAgencyId = DocumentNumbering.GstAgencyId;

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

    /// <summary>
    /// What the books show as sales before tax in the financial year starting in April of <paramref name="year"/>, in rupees,
    /// or null when they have no sales then or one can't be converted to rupees.
    /// </summary>
    public static decimal? BooksTurnover(CompanyData data, int year)
    {
        var start = new DateTime(year, 4, 1);
        var end = start.AddYears(1);
        var total = 0m;
        var any = false;
        foreach (var revenue in data.Revenues.Where(r => r.Date >= start && r.Date < end))
        {
            if (DisplayCurrency.FromNative(revenue.Total - revenue.TaxAmount, revenue.OriginalCurrency, "INR", revenue.Date) is not { } rupees)
                return null;
            total += rupees;
            any = true;
        }
        return any ? Math.Round(total, 0) : null;
    }

    /// <summary>The LUT ARN that covers an export on the date, or null when none was entered for its financial year.</summary>
    public static string? LutFor(TaxRegistration registration, DateTime date) =>
        registration.India?.Luts?.FirstOrDefault(l => l.Year == DocumentNumbering.FinancialYearOf(date))?.Arn is { Length: > 0 } arn ? arn : null;
}

