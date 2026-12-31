using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services.Accountants;

/// <summary>Which plan each company gets on a computer with the accountant licence, and the licence's three computers.</summary>
public class AccountantLicenceTests
{
    private static readonly DateTime Now = new(2027, 1, 15, 12, 0, 0, DateTimeKind.Utc);

    private sealed class FakePasses(string? plan) : IPlanPassReader
    {
        public string? ValidPlan(CompanyData data, DateTime nowUtc) => plan;
    }

    private static readonly IPlanPassReader NoPass = new FakePasses(null);

    [Fact]
    public void PracticeBooks_GetPremium_OnceTheMembershipIsVerified()
    {
        Assert.Equal(PlanTier.Premium, AccountantPlan.ForCompany(AccountantStanding.Verified, isPracticeBooks: true, clientPlan: null));
    }

    [Theory]
    [InlineData(AccountantStanding.Pending)]
    [InlineData(AccountantStanding.Declined)]
    public void PracticeBooks_StayFree_UntilTheMembershipIsVerified(AccountantStanding standing)
    {
        Assert.Equal(PlanTier.Free, AccountantPlan.ForCompany(standing, isPracticeBooks: true, clientPlan: null));
    }

    [Theory]
    [InlineData("premium", PlanTier.Premium)]
    [InlineData("premium_payroll", PlanTier.PremiumPayroll)]
    [InlineData("premium_payroll_ca", PlanTier.PremiumPayrollCanada)]
    public void ClientBooks_GetTheClientsPlan(string plan, PlanTier expected)
    {
        Assert.Equal(expected, AccountantPlan.ForCompany(AccountantStanding.Verified, isPracticeBooks: false, plan));
        Assert.Equal(expected, AccountantPlan.ForCompany(AccountantStanding.Pending, isPracticeBooks: false, plan));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ClientBooks_WithoutTheClientsPremium_AreFree(string? plan)
    {
        Assert.Equal(PlanTier.Free, AccountantPlan.ForCompany(AccountantStanding.Verified, isPracticeBooks: false, plan));
    }

    [Fact]
    public void AnAccountantPlan_NeverPassesToAClientsBooks()
    {
        Assert.Equal(PlanTier.Free, AccountantPlan.ForCompany(AccountantStanding.Verified, isPracticeBooks: false, "accountant"));
    }

    [Fact]
    public void ClientPlan_TakesThePlanPassInTheFile_First()
    {
        var row = new AccountantClient { Plan = "premium", PlanValidUntil = Now.AddDays(10) };

        Assert.Equal("premium_payroll", AccountantPlan.ClientPlan(new CompanyData(), row, Now, new FakePasses("premium_payroll")));
    }

    [Fact]
    public void ClientPlan_UsesTheAttachedKey_WhileItIsInDate()
    {
        var row = new AccountantClient { Plan = "premium_payroll", PlanValidUntil = Now.AddDays(1) };

        Assert.Equal("premium_payroll", AccountantPlan.ClientPlan(new CompanyData(), row, Now, NoPass));
    }

    [Fact]
    public void ClientPlan_IsNull_OnceTheAttachedKeyRunsOut()
    {
        var row = new AccountantClient { Plan = "premium", PlanValidUntil = Now.AddSeconds(-1) };

        Assert.Null(AccountantPlan.ClientPlan(new CompanyData(), row, Now, NoPass));
    }

    [Fact]
    public void ClientPlan_IsNull_WithoutAValidUntilDate_OrWithoutARow()
    {
        Assert.Null(AccountantPlan.ClientPlan(new CompanyData(), new AccountantClient { Plan = "premium" }, Now, NoPass));
        Assert.Null(AccountantPlan.ClientPlan(new CompanyData(), null, Now, NoPass));
    }

    [Fact]
    public void PracticeBooks_MatchByCompanyId_BeforeThePath()
    {
        var state = new AccountantState { PracticeCompanyId = "practice", PracticeFilePath = Path.Combine(Path.GetTempPath(), "Shah.argo") };

        Assert.True(AccountantPlan.IsPracticeBooks(state, "practice", Path.Combine(Path.GetTempPath(), "Elsewhere.argo")));
        Assert.False(AccountantPlan.IsPracticeBooks(state, "client", state.PracticeFilePath));
    }

    [Fact]
    public void PracticeBooks_MatchByPath_WhenEitherHasNoId()
    {
        var path = Path.Combine(Path.GetTempPath(), "Shah.argo");
        var state = new AccountantState { PracticeFilePath = path };

        Assert.True(AccountantPlan.IsPracticeBooks(state, "practice", path));
        Assert.False(AccountantPlan.IsPracticeBooks(state, null, Path.Combine(Path.GetTempPath(), "Other.argo")));
        Assert.False(AccountantPlan.IsPracticeBooks(new AccountantState(), null, path));
    }

    [Theory]
    [InlineData(0, "This computer only, 1 of 3 in use")]
    [InlineData(1, "This computer only, 1 of 3 in use")]
    [InlineData(2, "This computer and one more, 2 of 3 in use")]
    [InlineData(3, "This computer and 2 more, 3 of 3 in use")]
    public void Computers_CountThisComputerAndTheOthers_OutOfThree(int inUse, string expected)
    {
        Assert.Equal(expected, AccountantText.Computers(inUse, PlanTiers.ComputerLimit(PlanTier.Accountant)));
    }

    [Fact]
    public void WrongComputer_ForTheAccountantLicence_SaysHowManyComputersTheCheckCounted()
    {
        Assert.Contains("in use on 3 other computers, and it allows 3", AccountantText.WrongComputerMessage(PlanTier.Accountant, 3, 3));
        Assert.Contains("as many computers as it allows", AccountantText.WrongComputerMessage(PlanTier.Accountant));
        Assert.StartsWith("Your license key has been activated on a different device.", AccountantText.WrongComputerMessage(PlanTier.Premium, 1, 1));
    }

    [Fact]
    public void WrongComputer_ReadsTheCountFromTheRefusal()
    {
        var result = LicenseService.ReadValidateResponse(
            """{"success":false,"status":"wrong_device","message":"In use elsewhere","devices_used":3,"device_limit":3}""");

        Assert.Equal(LicenseValidationStatus.WrongDevice, result.Status);
        Assert.Equal(3, result.ComputersInUse);
        Assert.Equal(3, result.ComputerLimit);
    }

    [Theory]
    [InlineData("verified", AccountantStanding.Verified)]
    [InlineData("approved", AccountantStanding.Verified)]
    [InlineData("declined", AccountantStanding.Declined)]
    [InlineData("rejected", AccountantStanding.Declined)]
    [InlineData("pending", AccountantStanding.Pending)]
    [InlineData("something new", AccountantStanding.Pending)]
    [InlineData(null, AccountantStanding.Pending)]
    public void Standing_ReadsTheWebsitesWord_AndAnythingElseIsPending(string? status, AccountantStanding expected)
    {
        Assert.Equal(expected, AccountantStandings.FromServer(status));
        Assert.Equal(expected, AccountantStandings.FromServer(AccountantStandings.ToServer(expected)));
    }

    [Theory]
    [InlineData(0, AccountantLevel.Verified)]
    [InlineData(4, AccountantLevel.Verified)]
    [InlineData(5, AccountantLevel.Silver)]
    [InlineData(19, AccountantLevel.Silver)]
    [InlineData(20, AccountantLevel.Gold)]
    public void Level_IsSilverAtFivePayingClients_AndGoldAtTwenty(int payingClients, AccountantLevel expected)
    {
        Assert.Equal(expected, AccountantStandings.LevelFor(payingClients));
    }

    [Theory]
    [InlineData(4, "1 more paying client to reach Silver")]
    [InlineData(17, "3 more paying clients to reach Gold")]
    [InlineData(25, "Gold: listed first in Find an Argo accountant")]
    public void LevelProgress_SaysHowManyMoreClientsTheNextLevelNeeds(int payingClients, string expected)
    {
        Assert.Equal(expected, AccountantText.LevelProgress(payingClients));
    }

    [Theory]
    [InlineData(" shah co ", "SHAHCO", true)]
    [InlineData("abc", "ABC", false)]
    [InlineData("shah-co", "SHAH-CO", false)]
    [InlineData("a1234567890123456789", "A1234567890123456789", true)]
    [InlineData("a12345678901234567890", "A12345678901234567890", false)]
    public void AccountantCode_IsFourToTwentyLettersAndDigits(string typed, string normalized, bool valid)
    {
        Assert.Equal(normalized, AccountantCodes.Normalize(typed));
        Assert.Equal(valid, AccountantCodes.IsValid(typed));
    }

    [Fact]
    public void AccountantCode_GoesToTheWebsitesCheckoutLink_WithThePlanAndBillingChosen()
    {
        var link = ApiConfig.BaseUrl + "/a/shahco?to=checkout&via=code";

        Assert.Equal(link + "&billing=yearly&plan=premium", AccountantUrls.Checkout(link, "SHAHCO", "premium", yearly: true));
        Assert.Equal(link + "&billing=monthly&plan=premium_payroll", AccountantUrls.Checkout(null, "SHAHCO", "premium_payroll", yearly: false));
    }

    [Fact]
    public void AccountantCode_NeverOpensACheckoutLinkOffArgosWebsite()
    {
        Assert.StartsWith(ApiConfig.BaseUrl + "/a/shahco?", AccountantUrls.Checkout("https://example.com/pay", "SHAHCO", "premium", yearly: false));
    }

    [Fact]
    public void TheTermsLink_IsTheAccountantProgrammeTerms()
    {
        Assert.Equal(ApiConfig.BaseUrl + "/legal/accountant-terms.php", AccountantUrls.Terms);
    }
}
