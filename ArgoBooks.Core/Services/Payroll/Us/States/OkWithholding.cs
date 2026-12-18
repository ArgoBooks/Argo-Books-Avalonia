namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Oklahoma income tax withholding.</summary>
public sealed class OkWithholding : IUsStateWithholding
{
    public string State => "OK";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Oklahoma withholding is not built yet.");
}
