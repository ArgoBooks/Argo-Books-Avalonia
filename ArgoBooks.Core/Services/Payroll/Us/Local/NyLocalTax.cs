using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>New York's local taxes on wages.</summary>
public sealed class NyLocalTax : IUsLocalTax
{
    public string State => "NY";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("New York local taxes are not built yet.");
}
