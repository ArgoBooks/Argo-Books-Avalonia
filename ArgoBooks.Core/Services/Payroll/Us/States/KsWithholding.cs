namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Kansas income tax withholding.</summary>
public sealed class KsWithholding : IUsStateWithholding
{
    public string State => "KS";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Kansas withholding is not built yet.");
}
