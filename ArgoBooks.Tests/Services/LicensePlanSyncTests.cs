using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class LicensePlanSyncTests
{
    private static LicenseValidationResult Answer(LicenseValidationStatus status, string? plan = null) =>
        new() { Status = status, Plan = plan };

    [Fact]
    public void NewPlanFromServer_IsStored()
    {
        Assert.Equal("premium_payroll", LicensePlanSync.PlanToStore("premium", Answer(LicenseValidationStatus.Valid, "premium_payroll")));
        Assert.Equal("premium", LicensePlanSync.PlanToStore(null, Answer(LicenseValidationStatus.Valid, "premium")));
    }

    [Fact]
    public void SamePlan_NothingToStore()
    {
        Assert.Null(LicensePlanSync.PlanToStore("premium_payroll", Answer(LicenseValidationStatus.Valid, "premium_payroll")));
    }

    [Fact]
    public void NoPlanInAnswer_KeepsStored()
    {
        Assert.Null(LicensePlanSync.PlanToStore("premium_payroll_ca", Answer(LicenseValidationStatus.Valid)));
        Assert.Null(LicensePlanSync.PlanToStore("premium_payroll_ca", Answer(LicenseValidationStatus.Valid, "")));
    }

    [Fact]
    public void NetworkError_KeepsStored()
    {
        Assert.Null(LicensePlanSync.PlanToStore("premium", Answer(LicenseValidationStatus.NetworkError, "premium_payroll")));
        Assert.Null(LicensePlanSync.PlanToStore("premium", Answer(LicenseValidationStatus.RateLimited, "premium_payroll")));
    }

    [Fact]
    public void ExpiredAnswer_StoresNothing()
    {
        Assert.Null(LicensePlanSync.PlanToStore("premium", Answer(LicenseValidationStatus.ExpiredSubscription, "premium_payroll")));
    }

    [Fact]
    public void AppSumoFlag_IsStoredOnlyWhenAPassedCheckChangesIt()
    {
        var appSumo = new LicenseValidationResult { Status = LicenseValidationStatus.Valid, IsAppSumo = true };
        var other = new LicenseValidationResult { Status = LicenseValidationStatus.Valid, IsAppSumo = false };

        Assert.True(LicensePlanSync.AppSumoToStore(false, appSumo));
        Assert.False(LicensePlanSync.AppSumoToStore(true, other));
        Assert.Null(LicensePlanSync.AppSumoToStore(true, appSumo));
        Assert.Null(LicensePlanSync.AppSumoToStore(false, other));
        Assert.Null(LicensePlanSync.AppSumoToStore(true, Answer(LicenseValidationStatus.NetworkError)));
    }

    private static LicenseValidationResult Partner(LicenseValidationStatus status, string? partnerName) =>
        new() { Status = status, PartnerName = partnerName };

    [Fact]
    public void PartnerName_IsStoredWhenAPassedCheckNamesANewOne()
    {
        Assert.True(LicensePlanSync.PartnerNameChanged(null, Partner(LicenseValidationStatus.Valid, "CPA Ontario")));
        Assert.True(LicensePlanSync.PartnerNameChanged("CPA Ontario", Partner(LicenseValidationStatus.Valid, "ICAI")));
    }

    [Fact]
    public void SamePartnerName_NothingToStore()
    {
        Assert.False(LicensePlanSync.PartnerNameChanged("CPA Ontario", Partner(LicenseValidationStatus.Valid, "CPA Ontario")));
        Assert.False(LicensePlanSync.PartnerNameChanged(null, Partner(LicenseValidationStatus.Valid, null)));
        Assert.False(LicensePlanSync.PartnerNameChanged(null, Partner(LicenseValidationStatus.Valid, "  ")));
    }

    [Fact]
    public void PassedCheckWithoutPartnerName_ClearsTheStoredOne()
    {
        Assert.True(LicensePlanSync.PartnerNameChanged("CPA Ontario", Partner(LicenseValidationStatus.Valid, null)));
    }

    [Fact]
    public void FailedCheck_KeepsTheStoredPartnerName()
    {
        Assert.False(LicensePlanSync.PartnerNameChanged("CPA Ontario", Partner(LicenseValidationStatus.NetworkError, null)));
        Assert.False(LicensePlanSync.PartnerNameChanged("CPA Ontario", Partner(LicenseValidationStatus.RateLimited, "ICAI")));
        Assert.False(LicensePlanSync.PartnerNameChanged("CPA Ontario", Partner(LicenseValidationStatus.ExpiredSubscription, null)));
    }
}
