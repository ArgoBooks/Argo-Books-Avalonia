namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Minnesota income tax withholding.</summary>
public sealed class MnWithholding : IUsStateWithholding
{
    public string State => "MN";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Minnesota withholding is not built yet.");
}
