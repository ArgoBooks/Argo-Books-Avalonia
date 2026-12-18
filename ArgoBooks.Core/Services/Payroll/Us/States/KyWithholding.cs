namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Kentucky income tax withholding.</summary>
public sealed class KyWithholding : IUsStateWithholding
{
    public string State => "KY";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Kentucky withholding is not built yet.");
}
