using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Alabama's local taxes on wages.</summary>
public sealed class AlLocalTax : IUsLocalTax
{
    public string State => "AL";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("Alabama local taxes are not built yet.");
}
