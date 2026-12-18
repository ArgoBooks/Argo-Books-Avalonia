using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Indiana's local taxes on wages.</summary>
public sealed class InLocalTax : IUsLocalTax
{
    public string State => "IN";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("Indiana local taxes are not built yet.");
}
