using ArgoBooks.Core.Models;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class AppShellPlanTests : ModalViewModelTestBase, IDisposable
{
    private readonly AppShellViewModel _shell = new();
    private PlanStatusChangedEventArgs? _last;

    public AppShellPlanTests()
    {
        App.PlanStatusChanged += OnPlanStatusChanged;
    }

    private void OnPlanStatusChanged(object? sender, PlanStatusChangedEventArgs e) => _last = e;

    void IDisposable.Dispose()
    {
        App.PlanStatusChanged -= OnPlanStatusChanged;
        Dispose();
    }

    [Fact]
    public void PremiumOnly_HasNoPayroll()
    {
        Company.Settings.Company.Country = "Canada";

        _shell.SetPlanStatus(PlanTier.Premium);

        Assert.NotNull(_last);
        Assert.True(_last.HasPremium);
        Assert.False(_last.HasPayrollFeatures);
        Assert.Equal(PlanTier.Premium, _shell.SidebarViewModel.Plan);
        Assert.True(_shell.SidebarViewModel.HasPremium);
    }

    [Fact]
    public void Payroll_HasPayroll()
    {
        Company.Settings.Company.Country = "United States";

        _shell.SetPlanStatus(PlanTier.PremiumPayroll);

        Assert.NotNull(_last);
        Assert.True(_last.HasPremium);
        Assert.True(_last.HasPayrollFeatures);
    }

    [Fact]
    public void CanadianPayroll_UsCompany_HasNoPayroll()
    {
        Company.Settings.Company.Country = "United States";

        _shell.SetPlanStatus(PlanTier.PremiumPayrollCanada);

        Assert.NotNull(_last);
        Assert.True(_last.HasPremium);
        Assert.False(_last.HasPayrollFeatures);
    }

    [Fact]
    public void CountryChange_UpdatesPayroll()
    {
        Company.Settings.Company.Country = "Canada";
        _shell.SetPlanStatus(PlanTier.PremiumPayrollCanada);
        Assert.True(_last!.HasPayrollFeatures);

        Company.Settings.Company.Country = "United States";
        _last = null;
        _shell.ApplyFeatureVisibility(Company.Settings);

        Assert.NotNull(_last);
        Assert.True(_last.HasPremium);
        Assert.False(_last.HasPayrollFeatures);
    }

    [Fact]
    public void SetPlanStatusFalse_IsFree()
    {
        Company.Settings.Company.Country = "Canada";
        _shell.SetPlanStatus(PlanTier.PremiumPayroll);

        _shell.SetPlanStatus(false);

        Assert.Equal(PlanTier.Free, _shell.SidebarViewModel.Plan);
        Assert.NotNull(_last);
        Assert.False(_last.HasPremium);
        Assert.False(_last.HasPayrollFeatures);
    }

    [Fact]
    public void SetPartnerName_ShowsInTheHeaderOnlyWithPremium()
    {
        _shell.SetPlanStatus(PlanTier.Premium);
        _shell.SetPartnerName("CPA Ontario");

        Assert.Equal("Premium through CPA Ontario", _shell.HeaderViewModel.PartnerText);
        Assert.True(_shell.HeaderViewModel.ShowPartner);
        Assert.Equal("CPA Ontario", _shell.UpgradeModalViewModel.PartnerName);

        _shell.HeaderViewModel.HasPremium = false;
        Assert.False(_shell.HeaderViewModel.ShowPartner);
    }

    [Fact]
    public void SetPlanStatusFalse_ClearsThePartnerName()
    {
        _shell.SetPartnerName("CPA Ontario");

        _shell.SetPlanStatus(false);

        Assert.Null(_shell.HeaderViewModel.PartnerName);
        Assert.Null(_shell.UpgradeModalViewModel.PartnerName);
        Assert.False(_shell.HeaderViewModel.ShowPartner);
    }
}
