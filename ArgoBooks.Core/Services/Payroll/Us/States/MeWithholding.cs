namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Maine income tax withholding.</summary>
public sealed class MeWithholding : IUsStateWithholding
{
    public string State => "ME";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Maine withholding is not built yet.");
}
