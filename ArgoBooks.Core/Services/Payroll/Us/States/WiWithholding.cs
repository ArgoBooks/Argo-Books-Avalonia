namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Wisconsin income tax withholding.</summary>
public sealed class WiWithholding : IUsStateWithholding
{
    public string State => "WI";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Wisconsin withholding is not built yet.");
}
