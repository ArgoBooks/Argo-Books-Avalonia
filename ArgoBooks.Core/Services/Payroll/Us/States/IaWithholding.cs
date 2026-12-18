namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Iowa income tax withholding.</summary>
public sealed class IaWithholding : IUsStateWithholding
{
    public string State => "IA";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Iowa withholding is not built yet.");
}
