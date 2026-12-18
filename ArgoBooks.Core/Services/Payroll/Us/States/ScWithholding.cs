namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>South Carolina income tax withholding.</summary>
public sealed class ScWithholding : IUsStateWithholding
{
    public string State => "SC";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("South Carolina withholding is not built yet.");
}
