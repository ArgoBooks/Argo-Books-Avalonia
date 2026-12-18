namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>West Virginia income tax withholding.</summary>
public sealed class WvWithholding : IUsStateWithholding
{
    public string State => "WV";

    public bool IsImplemented => false;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input) =>
        throw new NotSupportedException("West Virginia withholding is not built yet.");
}
