namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Pennsylvania income tax withholding.</summary>
public sealed class PaWithholding : IUsStateWithholding
{
    public string State => "PA";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Pennsylvania withholding is not built yet.");
}
