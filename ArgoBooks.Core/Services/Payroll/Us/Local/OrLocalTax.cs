using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Oregon's local taxes on wages.</summary>
public sealed class OrLocalTax : IUsLocalTax
{
    public string State => "OR";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("Oregon local taxes are not built yet.");
}
