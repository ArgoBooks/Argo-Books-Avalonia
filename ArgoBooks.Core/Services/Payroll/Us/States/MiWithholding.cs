namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Michigan income tax withholding.</summary>
public sealed class MiWithholding : IUsStateWithholding
{
    public string State => "MI";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Michigan withholding is not built yet.");
}
