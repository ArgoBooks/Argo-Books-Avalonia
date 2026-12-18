namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>New Jersey income tax withholding.</summary>
public sealed class NjWithholding : IUsStateWithholding
{
    public string State => "NJ";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("New Jersey withholding is not built yet.");
}
