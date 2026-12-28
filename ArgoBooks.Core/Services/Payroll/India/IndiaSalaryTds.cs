using ArgoBooks.Core.Models.Payroll.India;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>The income tax to take from the month's salary, under the regime the employee chose.</summary>
public static class IndiaSalaryTds
{
    /// <param name="otherStatutory">The month's PF, ESI, Professional Tax and welfare fund lines, which the old regime deducts from taxable salary.</param>
    public static IReadOnlyList<IndiaStatutoryLine> Calculate(IndiaPayInput input, decimal grossPay, IReadOnlyList<IndiaStatutoryLine> otherStatutory) => [];
}
