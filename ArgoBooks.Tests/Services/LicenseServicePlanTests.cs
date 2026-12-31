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

    [Fact]
    public async Task SaveAndLoad_KeepsTheAccountantLicence()
    {
        await _licenseService.SaveLicenseAsync(true, "KEY", PlanTiers.ToServer(PlanTier.Accountant));

        Assert.Equal(PlanTier.Accountant, _licenseService.LoadPlanTier());
        Assert.Equal("accountant", _licenseService.GetStoredPlan());
    }

    [Fact]
    public void ValidateAnswer_ForAnAccountantKey_CarriesTheComputersAndTheMembershipCheck()
    {
        var result = LicenseService.ReadValidateResponse(
            "{\"success\":true,\"status\":\"valid\",\"plan\":\"accountant\",\"devices_used\":2,\"device_limit\":3,\"accountant_status\":\"verified\"}");

        Assert.Equal(LicenseValidationStatus.Valid, result.Status);
        Assert.Equal(PlanTier.Accountant, PlanTiers.FromServer(result.Plan));
        Assert.Equal(2, result.ComputersInUse);
        Assert.Equal(3, result.ComputerLimit);
        Assert.Equal("verified", result.AccountantStatus);
    }

    [Fact]
    public void ValidateAnswer_OnAFourthComputer_IsTheWrongDevice_WithAllThreeInUse()
    {
        var result = LicenseService.ReadValidateResponse(
            "{\"success\":false,\"status\":\"wrong_device\",\"devices_used\":3,\"device_limit\":3}");

        Assert.Equal(LicenseValidationStatus.WrongDevice, result.Status);
        Assert.Equal(3, result.ComputersInUse);
        Assert.Equal(3, result.ComputerLimit);
    }

    [Fact]
    public void ValidateAnswer_WithoutComputerCounts_LeavesThemUnknown()
    {
        var result = LicenseService.ReadValidateResponse("{\"success\":true,\"status\":\"valid\"}");

        Assert.Null(result.ComputersInUse);
        Assert.Null(result.ComputerLimit);
        Assert.Null(result.AccountantStatus);
    }
}
