using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Michigan's local taxes on wages.</summary>
public sealed class MiLocalTax : IUsLocalTax
{
    public string State => "MI";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("Michigan local taxes are not built yet.");
}
