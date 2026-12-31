using System.Reflection;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Ros;

/// <summary>The switch that keeps Argo Books from calling Revenue until the PIT3 connectivity tests pass (design 6.6).</summary>
public class IeLiveConnectionTests
{
    [Fact]
    public void TheLiveClientCantBeMadeWhileTheSwitchIsOff()
    {
        using IeRosCertificate certificate = IeRosTestKit.Certificate();

        Assert.Throws<IePayrollNotSupportedException>(() => IeLiveConnection.CreateRosClient(certificate, IeRosTestKit.Options()));
        Assert.Throws<IePayrollNotSupportedException>(IeLiveConnection.EnsureEnabled);
    }

    [Fact]
    public void TheSwitchIsTheOnlyWayToMakeAClient()
    {
        Assert.Empty(typeof(IeRosClient).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
    }
}
