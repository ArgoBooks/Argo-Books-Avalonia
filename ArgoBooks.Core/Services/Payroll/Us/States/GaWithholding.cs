namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Georgia income tax withholding.</summary>
public sealed class GaWithholding : IUsStateWithholding
{
    public string State => "GA";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Georgia withholding is not built yet.");
}
