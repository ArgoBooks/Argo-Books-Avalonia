namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Louisiana income tax withholding.</summary>
public sealed class LaWithholding : IUsStateWithholding
{
    public string State => "LA";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Louisiana withholding is not built yet.");
}
