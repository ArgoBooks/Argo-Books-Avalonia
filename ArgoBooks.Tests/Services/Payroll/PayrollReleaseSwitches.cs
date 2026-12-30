using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll;

/// <summary>Tests that turn a release switch run one at a time, because every test in the run reads the same two switches.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class PayrollReleaseSwitchesCollection
{
    public const string Name = "PayrollReleaseSwitches";
}

/// <summary>Sets the South African and Singapore payroll switches for one test and puts back what they were when it is disposed.</summary>
internal sealed class PayrollReleaseScope : IDisposable
{
    private readonly bool _southAfrica = ZaPayrollRelease.Ready;
    private readonly bool _singapore = SgPayrollRelease.Ready;

    public PayrollReleaseScope(bool southAfrica, bool singapore)
    {
        ZaPayrollRelease.Ready = southAfrica;
        SgPayrollRelease.Ready = singapore;
    }

    public void Dispose()
    {
        ZaPayrollRelease.Ready = _southAfrica;
        SgPayrollRelease.Ready = _singapore;
    }
}
