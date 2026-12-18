using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Ohio's local taxes on wages.</summary>
public sealed class OhLocalTax : IUsLocalTax
{
    public string State => "OH";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("Ohio local taxes are not built yet.");
}
