namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Vermont income tax withholding.</summary>
public sealed class VtWithholding : IUsStateWithholding
{
    public string State => "VT";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Vermont withholding is not built yet.");
}
