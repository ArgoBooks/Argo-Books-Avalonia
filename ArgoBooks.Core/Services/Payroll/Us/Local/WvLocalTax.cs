using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>West Virginia's local taxes on wages.</summary>
public sealed class WvLocalTax : IUsLocalTax
{
    public string State => "WV";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("West Virginia local taxes are not built yet.");
}
