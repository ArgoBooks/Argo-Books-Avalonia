using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll;

/// <summary>Tests that turn a release switch run one at a time, because every test in the run reads the same switches.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class PayrollReleaseSwitchesCollection
{
    public const string Name = "PayrollReleaseSwitches";
}

/// <summary>Sets the South African, Singapore and Irish payroll switches for one test, leaving any not given as they are, and puts back what they were when it is disposed.</summary>
internal sealed class PayrollReleaseScope : IDisposable
{
    private readonly bool _southAfrica = ZaPayrollRelease.Ready;
    private readonly bool _singapore = SgPayrollRelease.Ready;
    private readonly bool _ireland = IePayrollRelease.Ready;

    public PayrollReleaseScope(bool? southAfrica = null, bool? singapore = null, bool? ireland = null)
    {
        ZaPayrollRelease.Ready = southAfrica ?? _southAfrica;
        SgPayrollRelease.Ready = singapore ?? _singapore;
        IePayrollRelease.Ready = ireland ?? _ireland;
    }

    public void Dispose()
    {
        ZaPayrollRelease.Ready = _southAfrica;
        SgPayrollRelease.Ready = _singapore;
        IePayrollRelease.Ready = _ireland;
    }
}
