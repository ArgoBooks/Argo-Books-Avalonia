using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Pennsylvania's local taxes on wages.</summary>
public sealed class PaLocalTax : IUsLocalTax
{
    public string State => "PA";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("Pennsylvania local taxes are not built yet.");
}
