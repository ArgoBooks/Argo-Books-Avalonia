namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Mississippi income tax withholding.</summary>
public sealed class MsWithholding : IUsStateWithholding
{
    public string State => "MS";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Mississippi withholding is not built yet.");
}
