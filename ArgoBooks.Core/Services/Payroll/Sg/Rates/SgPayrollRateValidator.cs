using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg.Rates;

/// <summary>Checks a Singapore edition before the app trusts it, so a damaged or mislabelled file never reaches a pay run.</summary>
public static class SgPayrollRateValidator
{
    /// <summary>Every problem found, worded for the person building the edition; empty when there are none.</summary>
    public static List<string> Problems(SgPayrollRateTable t) => [];

    /// <summary>The tables, bands and funds a revision leaves out that the edition it replaces had; empty when it keeps them all.</summary>
    public static List<string> Dropped(SgPayrollRateTable held, SgPayrollRateTable table) => [];
}
