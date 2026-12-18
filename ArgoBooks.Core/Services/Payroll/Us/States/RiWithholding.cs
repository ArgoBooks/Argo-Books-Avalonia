namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Rhode Island income tax withholding.</summary>
public sealed class RiWithholding : IUsStateWithholding
{
    public string State => "RI";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Rhode Island withholding is not built yet.");
}
