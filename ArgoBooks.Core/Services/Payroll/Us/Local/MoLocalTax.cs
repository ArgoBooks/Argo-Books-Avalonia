using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Missouri's local taxes on wages.</summary>
public sealed class MoLocalTax : IUsLocalTax
{
    public string State => "MO";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("Missouri local taxes are not built yet.");
}
