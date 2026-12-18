namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Alabama income tax withholding.</summary>
public sealed class AlWithholding : IUsStateWithholding
{
    public string State => "AL";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Alabama withholding is not built yet.");
}
