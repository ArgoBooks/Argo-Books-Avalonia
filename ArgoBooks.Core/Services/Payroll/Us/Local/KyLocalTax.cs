using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Kentucky's local taxes on wages.</summary>
public sealed class KyLocalTax : IUsLocalTax
{
    public string State => "KY";

    public bool IsImplemented => false;

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("Kentucky local taxes are not built yet.");
}
