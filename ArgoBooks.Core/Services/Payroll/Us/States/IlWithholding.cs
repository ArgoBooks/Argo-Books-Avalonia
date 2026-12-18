namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Illinois income tax withholding.</summary>
public sealed class IlWithholding : IUsStateWithholding
{
    public string State => "IL";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Illinois withholding is not built yet.");
}
