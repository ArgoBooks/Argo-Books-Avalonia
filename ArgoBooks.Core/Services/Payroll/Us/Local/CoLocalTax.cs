using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Colorado's local taxes on wages.</summary>
public sealed class CoLocalTax : IUsLocalTax
{
    public string State => "CO";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("Colorado local taxes are not built yet.");
}
