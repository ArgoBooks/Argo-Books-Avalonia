using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Delaware's local taxes on wages.</summary>
public sealed class DeLocalTax : IUsLocalTax
{
    public string State => "DE";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("Delaware local taxes are not built yet.");
}
