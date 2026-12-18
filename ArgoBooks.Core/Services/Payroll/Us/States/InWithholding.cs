namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Indiana income tax withholding.</summary>
public sealed class InWithholding : IUsStateWithholding
{
    public string State => "IN";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Indiana withholding is not built yet.");
}
