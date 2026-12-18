namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Utah income tax withholding.</summary>
public sealed class UtWithholding : IUsStateWithholding
{
    public string State => "UT";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Utah withholding is not built yet.");
}
