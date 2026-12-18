namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Delaware income tax withholding.</summary>
public sealed class DeWithholding : IUsStateWithholding
{
    public string State => "DE";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Delaware withholding is not built yet.");
}
