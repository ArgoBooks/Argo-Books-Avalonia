using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class LicenseServicePlanTests
{
    private readonly LicenseServiceTests.MockGlobalSettingsService _settingsService = new();
    private readonly LicenseService _licenseService;

    public LicenseServicePlanTests()
    {
        _licenseService = new LicenseService(new LicenseServiceTests.MockEncryptionService(), _settingsService,
            new LicenseServiceTests.MockPlatformService(), new LicenseServiceTests.MockConnectivityService());
    }

    [Fact]
    public async Task SaveAndLoad_KeepsThePlan()
    {
        await _licenseService.SaveLicenseAsync(true, "KEY", "premium_payroll");

        Assert.Equal(PlanTier.PremiumPayroll, _licenseService.LoadPlanTier());
        Assert.Equal("premium_payroll", _licenseService.GetStoredPlan());
    }

    [Fact]
    public async Task LicenseWithoutPlan_ReadsAsCanadianPayroll()
    {
        await _licenseService.SaveLicenseAsync(true, "KEY");

        Assert.Equal(PlanTier.PremiumPayrollCanada, _licenseService.LoadPlanTier());
    }

    [Fact]
    public async Task NoPremium_IsFree()
    {
        await _licenseService.SaveLicenseAsync(false, "KEY", "premium_payroll");

        Assert.Equal(PlanTier.Free, _licenseService.LoadPlanTier());
    }

    [Fact]
    public void NoLicense_IsFree()
    {
        Assert.Equal(PlanTier.Free, _licenseService.LoadPlanTier());
    }

    [Fact]
    public void ValidateAnswer_CarriesPlan()
    {
        var result = LicenseService.ReadValidateResponse("{\"success\":true,\"status\":\"valid\",\"plan\":\"premium_payroll_ca\"}");

        Assert.Equal(LicenseValidationStatus.Valid, result.Status);
        Assert.Equal("premium_payroll_ca", result.Plan);
    }

    [Fact]
    public async Task SaveAndLoad_KeepsTheAppSumoFlag()
    {
        await _licenseService.SaveLicenseAsync(true, "KEY", "premium_payroll_ca", isAppSumo: true);
        Assert.True(_licenseService.IsAppSumoLicense());

        await _licenseService.SaveLicenseAsync(true, "KEY", "premium_payroll_ca");
        Assert.False(_licenseService.IsAppSumoLicense());
    }

    [Fact]
    public void ValidateAnswer_CarriesTheAppSumoFlag()
    {
        Assert.True(LicenseService.ReadValidateResponse("{\"success\":true,\"status\":\"valid\",\"appsumo\":true}").IsAppSumo);
        Assert.False(LicenseService.ReadValidateResponse("{\"success\":true,\"status\":\"valid\"}").IsAppSumo);
    }

    [Fact]
    public void ValidateAnswer_WithoutPlan_HasNullPlan()
    {
        var result = LicenseService.ReadValidateResponse("{\"success\":true,\"status\":\"valid\"}");

        Assert.Equal(LicenseValidationStatus.Valid, result.Status);
        Assert.Null(result.Plan);
    }

    [Fact]
    public void ValidateAnswer_CarriesThePartnerName()
    {
        var result = LicenseService.ReadValidateResponse("{\"success\":true,\"status\":\"valid\",\"partner_name\":\"CPA Ontario\"}");

        Assert.Equal("CPA Ontario", result.PartnerName);
    }

    [Fact]
    public void ValidateAnswer_WithNullOrMissingPartnerName_HasNoPartner()
    {
        Assert.Null(LicenseService.ReadValidateResponse("{\"success\":true,\"status\":\"valid\",\"partner_name\":null}").PartnerName);
        Assert.Null(LicenseService.ReadValidateResponse("{\"success\":true,\"status\":\"valid\"}").PartnerName);
        Assert.Null(LicenseService.ReadValidateResponse("{\"success\":true,\"status\":\"valid\",\"partner_name\":\" \"}").PartnerName);
    }

    [Fact]
    public void FailedValidateAnswer_HasNoPartner()
    {
        Assert.Null(LicenseService.ReadValidateResponse("{\"success\":false,\"status\":\"expired\",\"partner_name\":\"CPA Ontario\"}").PartnerName);
    }

    [Fact]
    public async Task SaveAndLoad_KeepsThePartnerName()
    {
        await _licenseService.SaveLicenseAsync(true, "KEY", "premium", partnerName: "CPA Ontario");
        Assert.Equal("CPA Ontario", _licenseService.GetPartnerName());

        await _licenseService.SaveLicenseAsync(true, "KEY", "premium");
        Assert.Null(_licenseService.GetPartnerName());
    }

    [Fact]
    public async Task NoPremium_HasNoPartnerName()
    {
        await _licenseService.SaveLicenseAsync(false, "KEY", "premium", partnerName: "CPA Ontario");

        Assert.Null(_licenseService.GetPartnerName());
    }

    [Fact]
    public void NoLicense_HasNoPartnerName()
    {
        Assert.Null(_licenseService.GetPartnerName());
    }
}
