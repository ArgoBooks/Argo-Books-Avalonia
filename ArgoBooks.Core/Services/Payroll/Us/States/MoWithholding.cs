namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Missouri income tax withholding.</summary>
public sealed class MoWithholding : IUsStateWithholding
{
    public string State => "MO";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Missouri withholding is not built yet.");
}
