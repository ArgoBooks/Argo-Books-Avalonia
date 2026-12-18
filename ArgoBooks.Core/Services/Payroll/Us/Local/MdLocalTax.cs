using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Maryland's local taxes on wages.</summary>
public sealed class MdLocalTax : IUsLocalTax
{
    public string State => "MD";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) =>
        throw new NotSupportedException("Maryland local taxes are not built yet.");
}
