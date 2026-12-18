namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Virginia income tax withholding.</summary>
public sealed class VaWithholding : IUsStateWithholding
{
    public string State => "VA";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Virginia withholding is not built yet.");
}
