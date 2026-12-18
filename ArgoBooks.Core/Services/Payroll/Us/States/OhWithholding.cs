namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Ohio income tax withholding.</summary>
public sealed class OhWithholding : IUsStateWithholding
{
    public string State => "OH";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Ohio withholding is not built yet.");
}
