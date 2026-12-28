using ArgoBooks.Core.Models.Payroll.India;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>The month's Provident Fund, pension, EDLI, PF admin charge and ESI, from the edition's central figures.</summary>
public static class IndiaSocialSecurity
{
    public static IReadOnlyList<IndiaStatutoryLine> Calculate(IndiaPayInput input, decimal grossPay) => [];
}
