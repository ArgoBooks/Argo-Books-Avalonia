namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Maryland income tax withholding.</summary>
public sealed class MdWithholding : IUsStateWithholding
{
    public string State => "MD";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("Maryland withholding is not built yet.");
}
