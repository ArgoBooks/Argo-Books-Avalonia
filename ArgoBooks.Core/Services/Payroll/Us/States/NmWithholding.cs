namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>New Mexico income tax withholding.</summary>
public sealed class NmWithholding : IUsStateWithholding
{
    public string State => "NM";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("New Mexico withholding is not built yet.");
}
