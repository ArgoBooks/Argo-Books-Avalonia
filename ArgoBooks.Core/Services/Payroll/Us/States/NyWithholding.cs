namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>New York income tax withholding.</summary>
public sealed class NyWithholding : IUsStateWithholding
{
    public string State => "NY";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("New York withholding is not built yet.");
}
