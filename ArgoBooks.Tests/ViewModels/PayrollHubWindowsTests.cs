using System.Reflection;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Closing a company closes the South African, Singapore and Irish payroll windows, which live on each country's hub rather than on the shell.</summary>
public class PayrollHubWindowsTests : ModalViewModelTestBase
{
    [Fact]
    public void TheSouthAfricanHub_ClosesEveryWindowItHolds()
    {
        var hub = new SouthAfricanHub();
        hub.PayRun.IsOpen = true;
        hub.PayRun.IsApproveConfirmOpen = true;

        hub.CloseForCompanyChange();

        Assert.False(hub.PayRun.IsOpen);
        Assert.False(hub.PayRun.IsApproveConfirmOpen);
        Assert.True(hub.PayRun.LetGoOfItsCompany);
    }

    [Fact]
    public void TheSingaporeHub_ClosesEveryWindowItHolds()
    {
        var hub = new SingaporeHub();
        hub.PayRun.IsOpen = true;
        hub.PayRun.IsApproveConfirmOpen = true;

        hub.CloseForCompanyChange();

        Assert.False(hub.PayRun.IsOpen);
        Assert.False(hub.PayRun.IsApproveConfirmOpen);
        Assert.True(hub.PayRun.LetGoOfItsCompany);
    }

    [Fact]
    public void TheIrishHub_ClosesEveryWindowItHolds()
    {
        var hub = new IrishHub();
        hub.PayRun.IsOpen = true;
        hub.PayRun.IsApproveConfirmOpen = true;
        hub.Rpn.IsOpen = true;

        hub.CloseForCompanyChange();

        Assert.False(hub.PayRun.IsOpen);
        Assert.False(hub.PayRun.IsApproveConfirmOpen);
        Assert.True(hub.PayRun.LetGoOfItsCompany);
        Assert.False(hub.Rpn.IsOpen);
    }

    [Fact]
    public void ClosingTheCompany_ReachesTheWindowsOnEveryHub()
    {
        var shell = new AppShellViewModel();
        var southAfrica = new SouthAfricanHub();
        var singapore = new SingaporeHub();
        var ireland = new IrishHub();
        HubField(typeof(ZaPayrollHubViewModel)).SetValue(shell, southAfrica);
        HubField(typeof(SgPayrollHubViewModel)).SetValue(shell, singapore);
        HubField(typeof(IePayrollHubViewModel)).SetValue(shell, ireland);
        southAfrica.PayRun.IsOpen = true;
        singapore.PayRun.IsOpen = true;
        ireland.PayRun.IsOpen = true;

        shell.CloseCompanyWindows();

        Assert.False(southAfrica.PayRun.IsOpen);
        Assert.False(singapore.PayRun.IsOpen);
        Assert.False(ireland.PayRun.IsOpen);
    }

    private static FieldInfo HubField(Type hub) =>
        typeof(AppShellViewModel).GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Single(f => f.FieldType == hub);

    private sealed class FakeWindow : ViewModelBase, ICompanyWindow
    {
        public bool IsOpen { get; set; }

        public bool IsApproveConfirmOpen { get; set; }

        public bool LetGoOfItsCompany { get; private set; }

        public void CloseForCompanyChange() => LetGoOfItsCompany = true;
    }

    private sealed class SouthAfricanHub : ZaPayrollHubViewModel
    {
        public FakeWindow PayRun { get; } = new();
    }

    private sealed class SingaporeHub : SgPayrollHubViewModel
    {
        public new FakeWindow PayRun { get; } = new();
    }

    private sealed class IrishHub : IePayrollHubViewModel
    {
        public new FakeWindow PayRun { get; } = new();
    }
}
