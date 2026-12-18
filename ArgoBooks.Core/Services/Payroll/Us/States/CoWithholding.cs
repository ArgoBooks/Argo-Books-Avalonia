namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Colorado income tax withholding.</summary>
public sealed class CoWithholding : IUsStateWithholding
{
    public string State => "CO";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Colorado withholding is not built yet.");
}
