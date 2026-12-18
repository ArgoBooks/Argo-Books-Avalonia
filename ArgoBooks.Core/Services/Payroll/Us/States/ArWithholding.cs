namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Arkansas income tax withholding.</summary>
public sealed class ArWithholding : IUsStateWithholding
{
    public string State => "AR";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Arkansas withholding is not built yet.");
}
