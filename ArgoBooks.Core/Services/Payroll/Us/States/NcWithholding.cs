namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>North Carolina income tax withholding.</summary>
public sealed class NcWithholding : IUsStateWithholding
{
    public string State => "NC";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("North Carolina withholding is not built yet.");
}
