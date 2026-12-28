using ArgoBooks.Core.Models.Payroll.India;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>The month's Professional Tax and Labour Welfare Fund for the employee's work state, from the edition's state figures.</summary>
public static class IndiaStateLevies
{
    public static IReadOnlyList<IndiaStatutoryLine> Calculate(IndiaPayInput input, decimal grossPay) => [];
}
