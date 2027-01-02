using System.Reflection;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Naersa;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;
using ArgoBooks.Tests.Services.Payroll.Ie.Ros;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Naersa;

/// <summary>R7's switch keeps Argo Books from calling NAERSA too, until NAERSA's EXT tests pass (design 7.5).</summary>
public class IeNaersaSwitchTests
{
    [Fact]
    public void TheLiveClientCantBeMadeWhileTheSwitchIsOff()
    {
        using IeRosCertificate certificate = IeRosTestKit.Certificate();

        IePayrollNotSupportedException e = Assert.Throws<IePayrollNotSupportedException>(() => IeNaersaClient.Create(certificate, IeRosTestKit.Options()));

        Assert.Equal("Argo Books doesn't connect to Revenue or NAERSA yet.", e.Message);
    }

    [Fact]
    public void TheSwitchIsTheOnlyWayToMakeAClient()
    {
        Assert.Empty(typeof(IeNaersaClient).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
    }
}
