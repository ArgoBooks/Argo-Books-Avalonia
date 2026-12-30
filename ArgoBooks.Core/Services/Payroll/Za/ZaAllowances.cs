using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Kilometre pay split for the certificate.</summary>
/// <param name="NotTaxable">The part up to SARS's rate a kilometre, which PAYE leaves alone.</param>
/// <param name="NotTaxableCode">3703 when that part is all the employee gets for travel, otherwise 3702.</param>
/// <param name="Taxable">The part above SARS's rate, taxed in full under 3722.</param>
public sealed record ZaKilometreSplit(decimal NotTaxable, string NotTaxableCode, decimal Taxable);

/// <summary>How much of a travel allowance and of kilometre pay counts as remuneration for PAYE.</summary>
public static class ZaAllowances
{
    /// <summary>The share of a travel allowance taxed through payroll: 80%, or 20% when at least 80% of the travel is for work.</summary>
    public static decimal TravelTaxable(decimal amount, bool mostlyBusiness, ZaAllowanceRates r) =>
        Cents(amount * (mostlyBusiness ? r.TravelInclusionMostlyBusiness : r.TravelInclusion));

    public static ZaKilometreSplit Kilometres(decimal km, decimal amountPaid, bool hasTravelAllowance, ZaAllowanceRates r)
    {
        if (r.KilometreRate <= 0m)
            throw new ZaPayrollNotSupportedException("Argo Books doesn't have SARS's rate a kilometre for this tax year.");

        decimal notTaxable = Math.Min(amountPaid, Cents(km * r.KilometreRate));
        decimal taxable = amountPaid - notTaxable;

        // SARS rejects a certificate with 3703 beside a travel allowance or taxed kilometre pay.
        string code = hasTravelAllowance || taxable != 0m ? ZaIrp5Codes.ReimbursiveTravel : ZaIrp5Codes.ReimbursiveTravelNotTaxable;
        return new ZaKilometreSplit(notTaxable, code, taxable);
    }

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
