namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Idaho income tax withholding.</summary>
public sealed class IdWithholding : IUsStateWithholding
{
    public string State => "ID";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Idaho withholding is not built yet.");
}
