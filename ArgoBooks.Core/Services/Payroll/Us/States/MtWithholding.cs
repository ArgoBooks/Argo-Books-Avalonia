namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Montana income tax withholding.</summary>
public sealed class MtWithholding : IUsStateWithholding
{
    public string State => "MT";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Montana withholding is not built yet.");
}
